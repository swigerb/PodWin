using System.Globalization;
using System.Text.RegularExpressions;

namespace PodWin.Core;

/// <summary>Why a create form can't be reviewed yet. The codes are stable; Presentation owns the localized text.</summary>
public enum ResourceCreateErrorCode
{
    NameRequired,
    NameTooLong,
    NameInvalidStart,
    NameInvalidCharacter,
    NameReserved,
    NameExists,
    NameExistsDifferingCase,
    TypeInvalid,
    SizeRequired,
    SizeOutOfRange,
    SubnetInvalid,
    SubnetHostBits,
    GatewayInvalid,
    GatewayOutsideSubnet,
    GatewayNeedsSubnet,
    Ipv6Required,
    OptionInvalid,
    OptionDuplicate,
    TooManyOptions
}

public sealed record ResourceCreateError(ResourceCreateErrorCode Code, int? Index = null);

/// <summary>
/// What a create did. <c>NotAttempted</c> means that no command ran: the person canceled, or the second check
/// ended it. <c>Failed</c> means that WSLc ran the command and refused it.
/// </summary>
public enum ResourceCreateStatus { Succeeded, AlreadyExists, Failed, Unknown, NotAttempted }

/// <summary>What one create command proved. Only an echo of the exact name proves success.</summary>
public enum ResourceCreatePortStatus { Succeeded, AlreadyExists, Failed, Unknown }

public sealed record ResourceCreateExecutionResult(ResourceCreateStatus Status, bool WasCanceled, string Message);

/// <summary>
/// The names that WSLc 3.1.0 accepts for networks and volumes: ASCII letters, digits, underscores, periods and
/// hyphens, 1 to 255 characters
/// (<see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslcsession/WSLCSession.cpp#L124-L139">ValidateName</see>,
/// <see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/service/inc/wslc.idl#L30-L32">limits</see>).
/// PodWin also requires a letter or digit first, so that a name never reads as an option.
/// </summary>
public static class ResourceNames
{
    public const int MaximumLength = 255;

    /// <summary>Null when the name is acceptable. Network names that WSLc or Docker predefine are refused for networks only.</summary>
    public static ResourceCreateErrorCode? Check(string? name, bool isNetwork)
    {
        if (string.IsNullOrWhiteSpace(name))
            return ResourceCreateErrorCode.NameRequired;
        if (name.Length > MaximumLength)
            return ResourceCreateErrorCode.NameTooLong;
        if (!name.All(IsAllowed))
            return ResourceCreateErrorCode.NameInvalidCharacter;
        if (!char.IsAsciiLetterOrDigit(name[0]))
            return ResourceCreateErrorCode.NameInvalidStart;
        // WSLc refuses bridge, host and none (WSLCNetworkMetadata.h#L24-L27), and Docker under it refuses "default" too.
        return isNetwork && NetworkNames.IsPredefined(name) ? ResourceCreateErrorCode.NameReserved : null;
    }

    private static bool IsAllowed(char value) => char.IsAsciiLetterOrDigit(value) || value is '_' or '-' or '.';
}

/// <summary>
/// Whether this host and client may create volumes and networks or connect containers. These actions use the CLI
/// route of removal and need WSLc 3.1.0 or later: the options that PodWin sends were checked against that source
/// only, and <c>--ipv6</c> does not exist in 3.0.3.
/// </summary>
public sealed record ResourceCreationCapability(IReadOnlyList<string> UnavailableReasons, bool ClientTooOld)
{
    private static readonly Version minimumClientVersion = new(3, 1, 0, 0);
    private static readonly Version cliFloor = new(3, 0, 3, 0);

    public bool IsAvailable => UnavailableReasons.Count == 0;

    public static ResourceCreationCapability Evaluate(RuntimeCapabilityContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var baseline = RuntimeCapabilities.Evaluate(context, RuntimeOperation.NetworkRemove);
        List<string> reasons = [.. baseline.UnavailableReasons];
        // An older, missing or malformed version already has its own reason from the baseline.
        var tooOld = RuntimeCapabilities.IsAtLeast(context.ClientVersion, cliFloor) &&
            !RuntimeCapabilities.IsAtLeast(context.ClientVersion, minimumClientVersion);
        if (tooOld)
            reasons.Add("Creating and connecting need WSLc 3.1.0 or later.");
        return new(reasons.AsReadOnly(), tooOld);
    }
}

internal static partial class ResourceCreateOutcome
{
    private const string alreadyExistsCode = "ERROR_ALREADY_EXISTS";

    /// <summary>
    /// The CLI prints the name of a created network or volume once, after the service accepted it, and nothing
    /// after a failure. A warning on stderr doesn't change that. A failure prints its message, then one line such as
    /// "Error code: ERROR_ALREADY_EXISTS", and then a hint
    /// (<see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslc/core/CLIExecutionContext.cpp#L31">ReportError</see>
    /// prints the three lines, and
    /// <see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/common/wslutil.cpp#L156">ERROR_ALREADY_EXISTS</see>
    /// is the code for a name that exists). Only that code says "already exists". The message can repeat what a person
    /// typed, so the same words anywhere else prove nothing. Runtime output is read here and never shown or kept.
    /// </summary>
    public static ResourceCreatePortStatus Classify(CommandResult result, string expectedName)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.ExitCode != 0)
            return string.Equals(ErrorCodeOf(result.StandardError), alreadyExistsCode, StringComparison.Ordinal)
                ? ResourceCreatePortStatus.AlreadyExists
                : ResourceCreatePortStatus.Failed;

        var lines = result.StandardOutput.Split(
            ['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length == 1 && string.Equals(lines[0], expectedName, StringComparison.Ordinal)
            ? ResourceCreatePortStatus.Succeeded
            : ResourceCreatePortStatus.Unknown;
    }

    /// <summary>
    /// Connect and disconnect print nothing when they worked, so exit code 0 and an empty output prove success. Any
    /// output means that the output contract changed, and the result is unknown. A warning on stderr doesn't change it.
    /// </summary>
    public static NetworkMutationPortStatus ClassifyAttachment(CommandResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.ExitCode != 0)
            return NetworkMutationPortStatus.Failed;
        return string.IsNullOrWhiteSpace(result.StandardOutput)
            ? NetworkMutationPortStatus.Succeeded
            : NetworkMutationPortStatus.Unknown;
    }

    // WSL localizes the label ("Fehlercode:", "Code d’erreur :", "エラー コード:") and never the code names, so the line
    // is known by its shape: some text, a colon and a bare code that ends the line. The message comes before it and the
    // hint after it, and the hint ends in a link or a sentence, never in a bare code.
    [GeneratedRegex(@"^[^\r\n]*?[:：][ \t]*(?<code>[A-Za-z0-9_]+)[ \t]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CodeLine();

    // The code on the last line that has the shape of the code line. The message comes first, and it can have that
    // shape too ("Name: data"), so the last such line is the code.
    internal static string? ErrorCodeOf(string standardError)
    {
        string? code = null;
        foreach (var line in standardError.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            if (CodeLine().Match(line) is { Success: true } match)
                code = match.Groups["code"].Value;
        return code;
    }

    public static string ToArgument(long value) => value.ToString(CultureInfo.InvariantCulture);
}
