using System.Security;

namespace PodWin.App.DirectStartup;

public enum DirectStartupStatus
{
    Enabled,
    Disabled,
    Stale,
    DisabledInWindowsSettings,
    Unavailable
}

public enum DirectStartupFailure
{
    None,
    ConsentRequired,
    ConsentMismatch,
    InvalidCommand,
    CommandUnavailable,
    StartupApprovalUnavailable,
    RegistryAccess
}

public enum WindowsStartupApprovalState
{
    Enabled,
    Disabled,
    Unknown
}

public sealed record DirectStartupResult(DirectStartupStatus? Status, DirectStartupFailure Failure = DirectStartupFailure.None)
{
    public string? Message => Failure switch
    {
        DirectStartupFailure.ConsentRequired => "Starting at sign-in requires explicit confirmation.",
        DirectStartupFailure.ConsentMismatch => "Confirmation is for a different startup command.",
        DirectStartupFailure.InvalidCommand => "The startup command is not valid.",
        DirectStartupFailure.CommandUnavailable => "The startup command could not be resolved for this installation.",
        DirectStartupFailure.StartupApprovalUnavailable => "Windows startup approval could not be determined.",
        DirectStartupFailure.RegistryAccess => "The Windows startup setting could not be read or changed.",
        _ => null
    };
}

public sealed record DirectStartupConsent(string Command);

public interface IDirectStartupCommandProvider
{
    string GetCommand();
}

public interface IDirectStartupStore
{
    string? ReadCommand();
    void WriteCommand(string command);
    void DeleteCommand();
}

public interface IWindowsStartupApprovalReader
{
    WindowsStartupApprovalState ReadState();
}

public sealed class DirectStartupRegistration(
    IDirectStartupStore store,
    IDirectStartupCommandProvider commandProvider,
    IWindowsStartupApprovalReader approvalReader)
{
    public const string ValueName = "PodWin";

    public DirectStartupResult GetStatus()
    {
        if (!TryResolveCommand(out var command, out var failure))
            return failure;
        if (!IsValidCommand(command))
            return Unavailable(DirectStartupFailure.InvalidCommand);

        try
        {
            return ReadStatus(command);
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            return Unavailable(DirectStartupFailure.RegistryAccess);
        }
    }

    public DirectStartupResult Enable(DirectStartupConsent? consent)
    {
        if (consent is null)
            return new(null, DirectStartupFailure.ConsentRequired);

        if (!TryResolveCommand(out var command, out var failure))
            return failure;
        if (!string.Equals(consent.Command, command, StringComparison.Ordinal))
            return new(null, DirectStartupFailure.ConsentMismatch);
        if (!IsValidCommand(command))
            return Unavailable(DirectStartupFailure.InvalidCommand);

        try
        {
            var approvalState = approvalReader.ReadState();
            if (approvalState == WindowsStartupApprovalState.Disabled)
                return new(DirectStartupStatus.DisabledInWindowsSettings);
            if (approvalState != WindowsStartupApprovalState.Enabled)
                return Unavailable(DirectStartupFailure.StartupApprovalUnavailable);

            store.WriteCommand(command);
            return ReadStatus(command);
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            return Unavailable(DirectStartupFailure.RegistryAccess);
        }
    }

    public DirectStartupResult Disable()
    {
        if (!TryResolveCommand(out var command, out var failure))
            return failure;
        if (!IsValidCommand(command))
            return Unavailable(DirectStartupFailure.InvalidCommand);

        try
        {
            store.DeleteCommand();
            return ReadStatus(command);
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            return Unavailable(DirectStartupFailure.RegistryAccess);
        }
    }

    private DirectStartupResult ReadStatus(string command)
    {
        var registered = store.ReadCommand();
        if (registered is null)
            return new(DirectStartupStatus.Disabled);
        if (!string.Equals(registered, command, StringComparison.Ordinal))
            return new(DirectStartupStatus.Stale);
        return approvalReader.ReadState() switch
        {
            WindowsStartupApprovalState.Enabled => new(DirectStartupStatus.Enabled),
            WindowsStartupApprovalState.Disabled => new(DirectStartupStatus.DisabledInWindowsSettings),
            _ => Unavailable(DirectStartupFailure.StartupApprovalUnavailable)
        };
    }

    private bool TryResolveCommand(out string command, out DirectStartupResult failure)
    {
        try
        {
            command = commandProvider.GetCommand();
        }
        catch (Exception ex) when (IsRegistryFailure(ex) || ex is InvalidOperationException)
        {
            command = string.Empty;
            failure = Unavailable(DirectStartupFailure.CommandUnavailable);
            return false;
        }

        failure = new(DirectStartupStatus.Unavailable);
        return true;
    }

    private static bool IsValidCommand(string command) =>
        !string.IsNullOrWhiteSpace(command) && command.Length <= 260 && !command.Contains('\0');

    private static bool IsRegistryFailure(Exception exception) =>
        exception is UnauthorizedAccessException or SecurityException or IOException;

    private static DirectStartupResult Unavailable(DirectStartupFailure failure) =>
        new(DirectStartupStatus.Unavailable, failure);
}
