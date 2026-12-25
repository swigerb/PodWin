using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// Test doubles for the shell launch. Nothing here starts wslc, wsl, wt.exe or Windows Terminal.

/// <summary>A clock that only moves when a test moves it, and that fires timers when it passes them.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly Lock gate = new();
    private readonly List<ManualTimer> timers = [];
    private long timestamp;
    private DateTimeOffset utc = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private Action? beforeNextRead;

    /// <summary>Runs once, just before the next read of the clock, so that a test lets time pass at one exact point.</summary>
    public void BeforeNextGetUtcNow(Action action) => Volatile.Write(ref beforeNextRead, action);

    public override DateTimeOffset GetUtcNow()
    {
        Interlocked.Exchange(ref beforeNextRead, null)?.Invoke();
        lock (gate) return utc;
    }

    public override long GetTimestamp()
    {
        lock (gate) return timestamp;
    }

    public override long TimestampFrequency => 1_000_000_000;

    /// <summary>How many timers wait for this clock. A wait on the real clock is not one of them.</summary>
    public int ArmedTimers
    {
        get { lock (gate) return timers.Count; }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    public void Advance(TimeSpan amount)
    {
        List<ManualTimer> due;
        lock (gate)
        {
            timestamp += (long)amount.TotalNanoseconds;
            utc += amount;
            due = [.. timers.Where(timer => timer.IsDue(timestamp))];
            foreach (var timer in due)
                timer.Rearm();
        }
        foreach (var timer in due)
            timer.Fire();
    }

    private void Register(ManualTimer timer)
    {
        lock (gate)
        {
            if (!timers.Contains(timer))
                timers.Add(timer);
        }
    }

    private void Unregister(ManualTimer timer)
    {
        lock (gate) timers.Remove(timer);
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private long? dueAt;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                lock (owner.gate) dueAt = null;
                owner.Unregister(this);
                return true;
            }
            lock (owner.gate) dueAt = owner.timestamp + (long)dueTime.TotalNanoseconds;
            owner.Register(this);
            return true;
        }

        public bool IsDue(long now) => dueAt is { } at && at <= now;

        public void Rearm()
        {
            dueAt = null;
            owner.timers.Remove(this);
        }

        public void Fire() => callback(state);

        public void Dispose() => owner.Unregister(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

internal static class ShellTestData
{
    /// <summary>The broker's own sentences are chosen by language. Tests that compare them say which language they mean.</summary>
    public static readonly System.Globalization.CultureInfo English = System.Globalization.CultureInfo.GetCultureInfo("en-US");

    public const string UserSid = "S-1-5-21-1111111111-2222222222-3333333333-1001";
    public const string OtherUserSid = "S-1-5-21-1111111111-2222222222-3333333333-1002";
    public const string PackageFamily = "MightyB.PodWin_d0y5j9g26c5nc";
    public const string InstallDirectory = @"C:\Program Files\WindowsApps\MightyB.PodWin_7.0.0.0_x64__d0y5j9g26c5nc";
    public const string LocalAppData = @"C:\Users\Test User\AppData\Local";
    public const string ProgramFiles = @"C:\Program Files";
    public static readonly string BrokerImage = Path.Combine(InstallDirectory, ShellPrograms.BrokerImage);
    public static readonly string AppImage = Path.Combine(InstallDirectory, ShellPrograms.AppImage);

    public static readonly string BrokerAlias = Path.Combine(
        LocalAppData, "Microsoft", "WindowsApps", PackageFamily, ShellPrograms.BrokerAlias);

    public static readonly string TerminalAlias = Path.Combine(
        LocalAppData, "Microsoft", "WindowsApps", WindowsTerminalLauncher.TerminalPackageFamily,
        WindowsTerminalLauncher.TerminalAlias);

    public static readonly string ContainerId = new('a', 64);

    public static ShellBrokerTexts Texts() => new(
        "Banner line", "Could not start", "No such shell", "Ended early", "Press Enter to close.");

    public static ShellLaunchRequest Request(
        string session = "PodWin", string? containerId = null, string shell = "/bin/sh") =>
        new(session, containerId ?? ContainerId, shell, Texts(), "Not started");

    public static ShellPeerIdentity Identity(
        string image, string? user = UserSid, ShellElevation elevation = ShellElevation.Standard,
        string? package = PackageFamily, DateTimeOffset? startedAt = null, bool running = true) =>
        new(4242, user, elevation, package, image, startedAt ?? new DateTimeOffset(2026, 12, 23, 11, 0, 0, TimeSpan.Zero), running);
}

internal sealed class FakeShellEnvironment : IShellEnvironment
{
    public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ShellTestData.BrokerAlias, ShellTestData.TerminalAlias
    };

    public HashSet<string> Packages { get; } = [WindowsTerminalLauncher.TerminalPackageFamily];

    public string? LocalAppDataFolder { get; set; } = ShellTestData.LocalAppData;

    public string? ProgramFilesFolder { get; set; } = ShellTestData.ProgramFiles;

    public string? CurrentPackageFamilyName { get; set; } = ShellTestData.PackageFamily;

    public string InstallDirectory { get; set; } = ShellTestData.InstallDirectory;

    public bool IsPackageInstalledForCurrentUser(string packageFamilyName) => Packages.Contains(packageFamilyName);

    public bool FileExists(string path) => Files.Contains(path);
}

internal static class ShellProcessPaths
{
    public static string Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    public static string PowerShell => Path.Combine(
        Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
}
