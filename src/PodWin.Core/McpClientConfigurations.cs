using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace PodWin.Core;

/// <summary>What one copy action on the Agent Sandboxes page puts on the clipboard.</summary>
public enum McpClientFormat
{
    /// <summary>The server entry: <c>command</c> and <c>args</c>.</summary>
    Json,
    /// <summary>The command line, quoted so that a shell runs it as one command.</summary>
    RawCommand,
    GitHubCopilot,
    VisualStudioCode,
    ClaudeDesktop
}

/// <summary>The shell that runs a raw command exactly as it is written.</summary>
public enum McpCommandShell
{
    Both,
    Cmd,
    PowerShell
}

/// <param name="Text">The command line.</param>
/// <param name="Shell">The shell that runs <paramref name="Text"/> as typed.</param>
/// <param name="PowerShellNeedsCallOperator">
/// A <see cref="McpCommandShell.Cmd"/> command whose program path is quoted also runs in PowerShell, after <c>&amp; </c>.
/// </param>
public sealed record McpRawCommand(string Text, McpCommandShell Shell, bool PowerShellNeedsCallOperator);

/// <summary>
/// Builds every text that a copy action puts on the clipboard from the issued sidecar command and its arguments.
/// The functions are pure: nothing here reads the PC, and nothing here is saved.
/// </summary>
public static class McpClientConfigurations
{
    public const string ServerName = "podwin";

    private const string newLine = "\r\n";
    private const string copilotUserFile = @"%USERPROFILE%\.copilot\mcp-config.json";
    private const string copilotFileName = "mcp-config.json";
    private const string copilotVariableFile = @"%COPILOT_HOME%\" + copilotFileName;

    // No Windows path holds these. Path.GetInvalidPathChars() leaves out the quote and the angle brackets.
    private static readonly char[] charactersNoPathHolds = [.. Path.GetInvalidPathChars(), '"', '<', '>'];

    private static readonly JsonSerializerOptions stringOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static bool IsPreset(McpClientFormat format) =>
        format is McpClientFormat.GitHubCopilot or McpClientFormat.VisualStudioCode or McpClientFormat.ClaudeDesktop;

    // Product names as the vendors' own pages write them.
    public static string DisplayName(McpClientFormat format) => format switch
    {
        McpClientFormat.GitHubCopilot => "GitHub Copilot",
        McpClientFormat.VisualStudioCode => "Visual Studio Code",
        McpClientFormat.ClaudeDesktop => "Claude Desktop",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Only a client preset has a product name.")
    };

    // GitHub Copilot and Visual Studio Code's Copilot harness read the same user file. It is in COPILOT_HOME when that
    // variable is set, and in .copilot under the user profile when it isn't. The caller passes the variable's value. The
    // text is only shown: nothing opens, checks or writes the path.
    public static string ConfigurationFile(McpClientFormat format, string? copilotHome = null) => format switch
    {
        McpClientFormat.GitHubCopilot or McpClientFormat.VisualStudioCode => CopilotFile(copilotHome),
        McpClientFormat.ClaudeDesktop => @"%APPDATA%\Claude\claude_desktop_config.json",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Only a client preset belongs in a file.")
    };

    // Only a full path names a folder. A bare name (".copilot-alt") or a drive without a folder ("C:") means the current
    // folder of the client, which is not known here, so the text names the variable instead. One pair of quotes around the
    // value is not part of the path, and a character that no path can hold (a stray quote, a line break) means that the
    // value is not a path.
    private static string CopilotFile(string? copilotHome)
    {
        var folder = copilotHome?.Trim();
        if (string.IsNullOrEmpty(folder))
            return copilotUserFile;
        if (folder.Length >= 2 && folder[0] == '"' && folder[^1] == '"')
            folder = folder[1..^1];
        var trimmed = folder.TrimEnd('\\', '/');
        return trimmed.Length > 0 && Path.IsPathFullyQualified(folder) && folder.IndexOfAny(charactersNoPathHolds) < 0
            ? trimmed + '\\' + copilotFileName
            : copilotVariableFile;
    }

    public static string Build(McpClientFormat format, string command, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(arguments);
        return format switch
        {
            McpClientFormat.Json => Document(null, ServerLines(command, arguments, false, false)),
            McpClientFormat.RawCommand => BuildRawCommand(command, arguments).Text,
            McpClientFormat.GitHubCopilot or McpClientFormat.VisualStudioCode =>
                Document(ServerName, ServerLines(command, arguments, true, true)),
            McpClientFormat.ClaudeDesktop => Document(ServerName, ServerLines(command, arguments, false, false)),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
        };
    }

    /// <summary>The issued configuration back as its command and arguments, or false when it is not that shape.</summary>
    public static bool TryParseLaunch(
        string? json, [NotNullWhen(true)] out string? command, out ImmutableArray<string> arguments)
    {
        command = null;
        arguments = [];
        if (string.IsNullOrWhiteSpace(json))
            return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("command", out var commandElement) ||
                commandElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(commandElement.GetString()) ||
                !root.TryGetProperty("args", out var argsElement) ||
                argsElement.ValueKind != JsonValueKind.Array)
                return false;
            var parsed = ImmutableArray.CreateBuilder<string>(argsElement.GetArrayLength());
            foreach (var argument in argsElement.EnumerateArray())
            {
                if (argument.ValueKind != JsonValueKind.String)
                    return false;
                parsed.Add(argument.GetString() ?? "");
            }
            command = commandElement.GetString()!;
            arguments = parsed.MoveToImmutable();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// A command line that cmd and PowerShell run as one command. Both shells take a plain token as it is and a
    /// double-quoted token in argument position. Neither takes a quoted program path alone: PowerShell needs
    /// <c>&amp; </c> first. <c>%</c> can't be quoted for cmd. <c>$</c>, the backtick and curly double quotes can't be
    /// double-quoted for PowerShell. A token with one of these is written for the shell that can take it.
    /// </summary>
    public static McpRawCommand BuildRawCommand(string command, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(arguments);
        string[] tokens = [command, .. arguments];
        if (tokens.Any(token => token.Length == 0 || token.Any(IsLineOrControl)))
            throw new ArgumentException("A command line can't hold an empty token or a control character.", nameof(command));

        var commandQuoted = !IsPlain(command);
        if (!tokens.Any(token => token.Any(IsHostileToCmd)))
        {
            var text = string.Join(' ', tokens.Select(token => IsPlain(token) ? token : '"' + token + '"'));
            var powerShellCanRun = !tokens.Any(token => token.Any(IsHostileToPowerShellDoubleQuotes));
            return new(text,
                !commandQuoted && powerShellCanRun ? McpCommandShell.Both : McpCommandShell.Cmd,
                commandQuoted && powerShellCanRun);
        }

        var quoted = string.Join(' ', tokens.Select(token => IsPlain(token) ? token : PowerShellSingleQuoted(token)));
        return new((commandQuoted ? "& " : "") + quoted, McpCommandShell.PowerShell, false);
    }

    private static string Document(string? serverName, IEnumerable<string> serverLines)
    {
        var lines = new List<string> { "{" };
        var indent = "  ";
        if (serverName is not null)
        {
            lines.Add(indent + "\"mcpServers\": {");
            lines.Add(indent + indent + Quote(serverName) + ": {");
            indent += "    ";
        }
        lines.AddRange(serverLines.Select(line => indent + line));
        if (serverName is not null)
        {
            lines.Add("    }");
            lines.Add("  }");
        }
        lines.Add("}");
        return string.Join(newLine, lines);
    }

    private static List<string> ServerLines(
        string command, IReadOnlyList<string> arguments, bool withType, bool withTools)
    {
        var lines = new List<string>();
        if (withType)
            lines.Add("\"type\": \"stdio\",");
        lines.Add("\"command\": " + Quote(command) + ",");
        var closing = withTools ? "]," : "]";
        if (arguments.Count == 0)
            lines.Add("\"args\": []" + (withTools ? "," : ""));
        else
        {
            lines.Add("\"args\": [");
            for (var index = 0; index < arguments.Count; index++)
                lines.Add("  " + Quote(arguments[index]) + (index < arguments.Count - 1 ? "," : ""));
            lines.Add(closing);
        }
        if (withTools)
            lines.Add("\"tools\": [\"*\"]");
        return lines;
    }

    private static string Quote(string value) => JsonSerializer.Serialize(value, stringOptions);

    // Letters and digits of any script, and the few marks that no shell reads as anything but part of a path.
    private static bool IsPlain(string token) => token.All(IsPlain);

    private static bool IsPlain(char c) =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-' or ':' or '\\' ||
        (c > 127 && char.IsLetterOrDigit(c));

    private static bool IsLineOrControl(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';

    private static bool IsHostileToCmd(char c) => c is '%' or '"';

    private static bool IsHostileToPowerShellDoubleQuotes(char c) =>
        c is '$' or '`' or '"' or '\u201C' or '\u201D' or '\u201E';

    // PowerShell reads the curly single quotes as quote marks too.
    private static string PowerShellSingleQuoted(string token)
    {
        var text = new StringBuilder("'");
        foreach (var c in token)
        {
            text.Append(c);
            if (c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B')
                text.Append(c);
        }
        return text.Append('\'').ToString();
    }
}
