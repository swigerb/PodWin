using System.Security;
using PodWin.App.DirectStartup;

namespace PodWin.Core.Tests;

public sealed class DirectStartupRegistrationTests
{
    private const string command = "\"C:\\Users\\User\\PodWin.exe\"";
    private const string secret = "registry-detail-must-not-be-shown";

    [Fact]
    public void MissingConsentReturnsBeforeResolvingCommandOrTouchingStore()
    {
        var provider = new FakeProvider("\0");
        var store = new FakeStore();
        var approval = new FakeApproval();
        var missing = new DirectStartupRegistration(store, provider, approval).Enable(null);

        Assert.Equal(DirectStartupFailure.ConsentRequired, missing.Failure);
        Assert.Equal(0, provider.Calls);
        Assert.Equal(0, store.Calls);
        Assert.Equal(0, approval.Calls);
    }

    [Fact]
    public void DifferentConsentReturnsBeforeStoreAccess()
    {
        var provider = new FakeProvider(command);
        var store = new FakeStore();
        var approval = new FakeApproval();
        var different = new DirectStartupRegistration(store, provider, approval).Enable(new("another command"));

        Assert.Equal(DirectStartupFailure.ConsentMismatch, different.Failure);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(0, store.Calls);
        Assert.Equal(0, approval.Calls);
    }

    [Fact]
    public void DifferentConsentIsRejectedBeforeValidatingAnInvalidCommand()
    {
        var store = new FakeStore();
        var result = Create(store, provider: new FakeProvider("\0")).Enable(new("another command"));

        Assert.Equal(DirectStartupFailure.ConsentMismatch, result.Failure);
        Assert.Equal(0, store.Calls);
    }

    [Theory]
    [InlineData(null, WindowsStartupApprovalState.Enabled, DirectStartupStatus.Disabled)]
    [InlineData("old command", WindowsStartupApprovalState.Enabled, DirectStartupStatus.Stale)]
    [InlineData("\"C:\\Users\\User\\PodWin.exe\"", WindowsStartupApprovalState.Enabled, DirectStartupStatus.Enabled)]
    [InlineData("\"C:\\Users\\User\\PodWin.exe\"", WindowsStartupApprovalState.Disabled, DirectStartupStatus.DisabledInWindowsSettings)]
    [InlineData("\"C:\\Users\\User\\PodWin.exe\"", WindowsStartupApprovalState.Unknown, DirectStartupStatus.Unavailable)]
    public void StatusReportsTheObservedRunValueAndReadsWindowsApprovalOnlyForItsOwnCommand(
        string? storedCommand, WindowsStartupApprovalState approvalState, DirectStartupStatus expected)
    {
        var approval = new FakeApproval { State = approvalState };
        var registration = Create(new FakeStore { Command = storedCommand }, approval: approval);

        var result = registration.GetStatus();
        Assert.Equal(expected, result.Status);
        Assert.Equal(storedCommand == command ? 1 : 0, approval.Calls);
        Assert.Equal(approvalState == WindowsStartupApprovalState.Unknown
            ? DirectStartupFailure.StartupApprovalUnavailable
            : DirectStartupFailure.None, result.Failure);
    }

    [Fact]
    public void EnableWritesTheConsentedCommandAndDisableDeletesOnlyTheOwnedValue()
    {
        var store = new FakeStore();
        var registration = Create(store);

        var enabled = registration.Enable(new(command));
        Assert.Equal(DirectStartupStatus.Enabled, enabled.Status);
        Assert.Equal(command, store.Command);
        Assert.Equal(1, store.WriteCalls);

        var disabled = registration.Disable();
        Assert.Equal(DirectStartupStatus.Disabled, disabled.Status);
        Assert.Null(store.Command);
        Assert.Equal(1, store.DeleteCalls);
        Assert.Equal(DirectStartupRegistration.ValueName, "PodWin");
    }

    [Fact]
    public void EnableDoesNotOverrideWindowsStartupAppsChoice()
    {
        var store = new FakeStore();
        var approval = new FakeApproval { State = WindowsStartupApprovalState.Disabled };
        var result = Create(store, approval: approval).Enable(new(command));

        Assert.Equal(DirectStartupStatus.DisabledInWindowsSettings, result.Status);
        Assert.Equal(0, store.Calls);
        Assert.Equal(1, approval.Calls);
    }

    [Fact]
    public void EnableDoesNotWriteWhenWindowsStartupApprovalIsUnknown()
    {
        var store = new FakeStore();
        var approval = new FakeApproval { State = WindowsStartupApprovalState.Unknown };
        var result = Create(store, approval: approval).Enable(new(command));

        Assert.Equal(DirectStartupStatus.Unavailable, result.Status);
        Assert.Equal(DirectStartupFailure.StartupApprovalUnavailable, result.Failure);
        Assert.Equal("Windows startup approval could not be determined.", result.Message);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public void InvalidCommandIsRejectedAfterMatchingConsentWithoutStoreAccess()
    {
        var store = new FakeStore();
        var result = Create(store, provider: new FakeProvider(new string('x', 261)))
            .Enable(new(new string('x', 261)));

        Assert.Equal(DirectStartupStatus.Unavailable, result.Status);
        Assert.Equal(DirectStartupFailure.InvalidCommand, result.Failure);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public void DisableRejectsInvalidCommandBeforeStoreAccess()
    {
        var store = new FakeStore { Command = command };
        var result = Create(store, provider: new FakeProvider("\0")).Disable();

        Assert.Equal(DirectStartupStatus.Unavailable, result.Status);
        Assert.Equal(DirectStartupFailure.InvalidCommand, result.Failure);
        Assert.Equal(0, store.Calls);
        Assert.Equal(command, store.Command);
    }

    [Theory]
    [MemberData(nameof(RegistryFailures))]
    public void ReadWriteAndDeleteFailuresAreUnavailableWithFixedMessages(Exception failure)
    {
        var read = Create(new FakeStore { ReadFailure = failure }).GetStatus();
        var write = Create(new FakeStore { WriteFailure = failure }).Enable(new(command));
        var delete = Create(new FakeStore { DeleteFailure = failure }).Disable();

        AssertUnavailable(read);
        AssertUnavailable(write);
        AssertUnavailable(delete);
    }

    public static TheoryData<Exception> RegistryFailures => new()
    {
        new UnauthorizedAccessException(secret),
        new SecurityException(secret),
        new IOException(secret)
    };

    private static void AssertUnavailable(DirectStartupResult result)
    {
        Assert.Equal(DirectStartupStatus.Unavailable, result.Status);
        Assert.Equal(DirectStartupFailure.RegistryAccess, result.Failure);
        Assert.Equal("The Windows startup setting could not be read or changed.", result.Message);
        Assert.DoesNotContain(secret, result.Message);
    }

    private static DirectStartupRegistration Create(
        FakeStore? store = null,
        FakeProvider? provider = null,
        FakeApproval? approval = null) =>
        new(store ?? new FakeStore(), provider ?? new FakeProvider(command), approval ?? new FakeApproval());

    private sealed class FakeProvider(string value) : IDirectStartupCommandProvider
    {
        public int Calls { get; private set; }
        public string GetCommand()
        {
            Calls++;
            return value;
        }
    }

    private sealed class FakeStore : IDirectStartupStore
    {
        public int Calls => ReadCalls + WriteCalls + DeleteCalls;
        public int ReadCalls { get; private set; }
        public int WriteCalls { get; private set; }
        public int DeleteCalls { get; private set; }
        public string? Command { get; set; }
        public Exception? ReadFailure { get; init; }
        public Exception? WriteFailure { get; init; }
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
            if (WriteFailure is not null) throw WriteFailure;
            Command = value;
        }

        public void DeleteCommand()
        {
            DeleteCalls++;
            if (DeleteFailure is not null) throw DeleteFailure;
            Command = null;
        }
    }

    private sealed class FakeApproval : IWindowsStartupApprovalReader
    {
        public int Calls { get; private set; }
        public WindowsStartupApprovalState State { get; init; } = WindowsStartupApprovalState.Enabled;
        public WindowsStartupApprovalState ReadState()
        {
            Calls++;
            return State;
        }
    }
}
