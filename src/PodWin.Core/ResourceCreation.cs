using System.Globalization;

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

    /// <summary>Null when the name is acceptable. Network names that WSLc reserves are refused for networks only.</summary>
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
        // The service refuses these three names, see WSLCNetworkMetadata.h#L24-L27.
        return isNetwork && NetworkNames.IsReserved(name) ? ResourceCreateErrorCode.NameReserved : null;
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

internal static class ResourceCreateOutcome
{
    private const string alreadyExistsToken = "ERROR_ALREADY_EXISTS";

    /// <summary>
    /// The CLI prints the name of a created network or volume once, after the service accepted it, and nothing
    /// after a failure. A warning on stderr doesn't change that. A failure names its code in "Error code:", and
    /// <see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/common/wslutil.cpp#L156">ERROR_ALREADY_EXISTS</see>
    /// is the code for a name that exists. Runtime output is read here and never shown or kept.
    /// </summary>
    public static ResourceCreatePortStatus Classify(CommandResult result, string expectedName)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.ExitCode != 0)
            return ContainsToken(result.StandardError, alreadyExistsToken)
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

    private static bool ContainsToken(string text, string token)
    {
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            var end = index + token.Length;
            if ((index == 0 || !IsIdentifierCharacter(text[index - 1])) &&
                (end == text.Length || !IsIdentifierCharacter(text[end])))
                return true;
            index = end;
        }
        return false;
    }

    private static bool IsIdentifierCharacter(char value) =>
        char.IsAsciiLetterOrDigit(value) || value == '_';

    public static string ToArgument(long value) => value.ToString(CultureInfo.InvariantCulture);
}
