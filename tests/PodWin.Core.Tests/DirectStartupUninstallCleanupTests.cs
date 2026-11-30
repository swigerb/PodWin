using System.Security;
using PodWin.App.DirectStartup;

namespace PodWin.Core.Tests;

public sealed class DirectStartupUninstallCleanupTests
{
    private const string command = "\"C:\\Users\\User\\AppData\\Local\\PodWin\\PodWin.exe\"";

    [Fact]
    public void RemovesTheValueThatLaunchesThisInstallation()
    {
        var store = new FakeStore { Command = command };

        Assert.Equal(DirectStartupUninstallOutcome.Removed, Cleanup(store).Run());
        Assert.Equal(1, store.DeleteCalls);
        Assert.Null(store.Command);
    }

    [Fact]
    public void DoesNotDeleteWhenNothingIsRegistered()
    {
        var store = new FakeStore();

        Assert.Equal(DirectStartupUninstallOutcome.NotRegistered, Cleanup(store).Run());
        Assert.Equal(0, store.DeleteCalls);
    }

    [Fact]
    public void KeepsAValueThatLaunchesAnotherInstallation()
    {
        const string other = "\"C:\\Other\\PodWin.exe\"";
        var store = new FakeStore { Command = other };

        Assert.Equal(DirectStartupUninstallOutcome.KeptDifferentCommand, Cleanup(store).Run());
        Assert.Equal(0, store.DeleteCalls);
        Assert.Equal(other, store.Command);
    }

    [Fact]
    public void UnresolvedInstallationNeverTouchesTheStore()
    {
        var store = new FakeStore { Command = command };

        Assert.Equal(DirectStartupUninstallOutcome.CommandUnavailable,
            new DirectStartupUninstallCleanup(store, new FakeProvider(null)).Run());
        Assert.Equal(0, store.Calls);
    }

    [Theory]
    [InlineData("access")]
    [InlineData("security")]
    [InlineData("io")]
    public void RegistryFailuresAreContained(string kind)
    {
        Assert.Equal(DirectStartupUninstallOutcome.RegistryAccess,
            Cleanup(new FakeStore { ReadFailure = Failure(kind) }).Run());

        var deleting = new FakeStore { Command = command, DeleteFailure = Failure(kind) };
        Assert.Equal(DirectStartupUninstallOutcome.RegistryAccess, Cleanup(deleting).Run());
        Assert.Equal(command, deleting.Command);
    }

    [Fact]
    public void DirectUninstallHookIsRegisteredBeforeVelopackRuns()
    {
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", "Program.cs"));
        var build = program.IndexOf("Velopack.VelopackApp.Build()", StringComparison.Ordinal);
        var hook = program.IndexOf(".OnBeforeUninstallFastCallback(", StringComparison.Ordinal);
        var run = program.IndexOf(".Run();", StringComparison.Ordinal);

        Assert.True(build >= 0 && build < hook && hook < run, "The uninstall hook must be registered on the Velopack builder before Run().");
        Assert.Contains("new DirectStartup.DirectStartupUninstallCleanup(", program);
    }

    private static DirectStartupUninstallCleanup Cleanup(FakeStore store) => new(store, new FakeProvider(command));

    private static Exception Failure(string kind) => kind switch
    {
        "access" => new UnauthorizedAccessException(),
        "security" => new SecurityException(),
        _ => new IOException()
    };

    private sealed class FakeProvider(string? value) : IDirectStartupCommandProvider
    {
        public string GetCommand() => value ?? throw new InvalidOperationException("Not an installed Direct build.");
    }

    private sealed class FakeStore : IDirectStartupStore
    {
        public int Calls => ReadCalls + WriteCalls + DeleteCalls;
        public int ReadCalls { get; private set; }
        public int WriteCalls { get; private set; }
        public int DeleteCalls { get; private set; }
        public string? Command { get; set; }
        public Exception? ReadFailure { get; init; }
        public Exception? DeleteFailure { get; init; }

        public string? ReadCommand()
        {
            ReadCalls++;
            if (ReadFailure is not null) throw ReadFailure;
            return Command;
        }

        public void WriteCommand(string value)
        {
            WriteCalls++;
            Command = value;
        }

        public void DeleteCommand()
        {
            DeleteCalls++;
            if (DeleteFailure is not null) throw DeleteFailure;
            Command = null;
        }
    }
}
