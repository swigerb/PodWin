using System.Security;

namespace PodWin.App.DirectStartup;

public enum DirectStartupUninstallOutcome
{
    NotRegistered,
    Removed,
    KeptDifferentCommand,
    CommandUnavailable,
    RegistryAccess
}

// Runs inside Velopack's uninstall hook: local, bounded, and noninteractive. It removes only
// the Run value that launches this installation and never touches WSLc state.
public sealed class DirectStartupUninstallCleanup(IDirectStartupStore store, IDirectStartupCommandProvider commandProvider)
{
    public DirectStartupUninstallOutcome Run()
    {
        string command;
        try
        {
            command = commandProvider.GetCommand();
        }
        catch (Exception ex) when (ex is InvalidOperationException || IsRegistryFailure(ex))
        {
            return DirectStartupUninstallOutcome.CommandUnavailable;
        }

        try
        {
            var registered = store.ReadCommand();
            if (registered is null)
                return DirectStartupUninstallOutcome.NotRegistered;
            if (!string.Equals(registered, command, StringComparison.Ordinal))
                return DirectStartupUninstallOutcome.KeptDifferentCommand;
            store.DeleteCommand();
            return DirectStartupUninstallOutcome.Removed;
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            return DirectStartupUninstallOutcome.RegistryAccess;
        }
    }

    private static bool IsRegistryFailure(Exception exception) =>
        exception is UnauthorizedAccessException or SecurityException or IOException;
}
