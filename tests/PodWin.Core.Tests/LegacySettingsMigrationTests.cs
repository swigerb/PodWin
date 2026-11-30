using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Every fixture lives under a unique temp root. Junctions are created with mklink /J (no privilege
// needed); symlinks need Developer Mode or elevation. xUnit 2.9 has no runtime Assert.Skip, so a
// symlink fixture that cannot be created returns early and writes a SKIPPED line to the output.
[SupportedOSPlatform("windows")]
public sealed class LegacySettingsMigrationTests : IDisposable
{
    private static readonly DateTime legacyWriteTime = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly byte[] legacyBytes = Encoding.UTF8.GetBytes("{ \"SchemaVersion\" : 2,\r\n  \"Appearance\": \"Dark\" }\n");
    private readonly string root = Path.Combine(Path.GetTempPath(), "podwin-legacy-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> links = [];
    private static readonly string[] expectedDecoratorEvents = ["migrate", "save", "load", "save", "load"];
    private static readonly string[] expectedRetryEvents = ["load"];

    public LegacySettingsMigrationTests() => Directory.CreateDirectory(root);

    private string Legacy => Path.Combine(root, "legacy");
    private string Settings => Path.Combine(root, "settings");
    private string LegacyFile => Path.Combine(Legacy, LegacySettingsMigration.FileName);
    private string Destination => Path.Combine(Settings, LegacySettingsMigration.FileName);

    public void Dispose()
    {
        // Links are removed one by one so the recursive delete never follows a target outside the root.
        foreach (var link in links)
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            else File.Delete(link);
        }
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task CopiesValidLegacyBytesExactlyAndLeavesLegacyUntouched()
    {
        WriteLegacy(legacyBytes);

        var result = await Run();

        Assert.Equal(SettingsMigrationOutcome.Copied, result.Outcome);
        Assert.Null(result.HResult);
        Assert.Equal(legacyBytes, File.ReadAllBytes(Destination));
        Assert.Equal(legacyBytes, File.ReadAllBytes(LegacyFile));
        Assert.Equal(legacyWriteTime, File.GetLastWriteTimeUtc(LegacyFile));
    }

    [Fact]
    public async Task SecondRunIsNoOpWhenDestinationExists()
    {
        WriteLegacy(legacyBytes);
        Assert.Equal(SettingsMigrationOutcome.Copied, (await Run()).Outcome);
        var userBytes = Encoding.UTF8.GetBytes("{\"SchemaVersion\":2,\"Appearance\":\"Light\"}");
        File.WriteAllBytes(Destination, userBytes);

        var result = await Run();

        Assert.Equal(SettingsMigrationOutcome.AlreadyPresent, result.Outcome);
        Assert.Equal(userBytes, File.ReadAllBytes(Destination));
        Assert.Equal(legacyBytes, File.ReadAllBytes(LegacyFile));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"SchemaVersion\":99,\"Appearance\":\"Dark\"}")]
    [InlineData("{}")]
    public async Task NeverOverwritesCorruptOrNewerSchemaDestination(string destinationText)
    {
        WriteLegacy(legacyBytes);
        Directory.CreateDirectory(Settings);
        var destinationBytes = Encoding.UTF8.GetBytes(destinationText);
        File.WriteAllBytes(Destination, destinationBytes);

        var result = await Run();

        Assert.Equal(SettingsMigrationOutcome.AlreadyPresent, result.Outcome);
        Assert.Equal(destinationBytes, File.ReadAllBytes(Destination));
    }

    [Fact]
    public async Task NoLegacyDirectoryOrFileReturnsNoLegacyAndCreatesNoLegacyArtifacts()
    {
        Assert.Equal(SettingsMigrationOutcome.NoLegacy, (await Run()).Outcome);
        Assert.False(Directory.Exists(Legacy));

        Directory.CreateDirectory(Legacy);

        Assert.Equal(SettingsMigrationOutcome.NoLegacy, (await Run()).Outcome);
        Assert.Empty(Directory.GetFileSystemEntries(Legacy));
    }

    [Fact]
    public async Task IgnoresSiblingFilesInLegacyRoot()
    {
        Directory.CreateDirectory(Path.Combine(Legacy, "logs"));
        File.WriteAllText(Path.Combine(Legacy, "settings.json.tmp"), "{\"SchemaVersion\":2}");
        File.WriteAllText(Path.Combine(Legacy, "foo.json"), "{\"SchemaVersion\":2}");
        File.WriteAllText(Path.Combine(Legacy, "logs", "x"), "log");
        var before = Directory.GetFileSystemEntries(Legacy, "*", SearchOption.AllDirectories).Order().ToArray();

        var result = await Run();

        Assert.Equal(SettingsMigrationOutcome.NoLegacy, result.Outcome);
        Assert.False(File.Exists(Destination));
        Assert.Equal(before, Directory.GetFileSystemEntries(Legacy, "*", SearchOption.AllDirectories).Order().ToArray());
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("oversized")]
    [InlineData("not json")]
    [InlineData("array")]
    [InlineData("missing SchemaVersion")]
    [InlineData("string SchemaVersion")]
    [InlineData("negative SchemaVersion")]
    [InlineData("fractional SchemaVersion")]
    [InlineData("depth 33")]
    public async Task RejectsOversizedEmptyAndInvalidJson(string kind)
    {
        var content = kind switch
        {
            "empty" => Array.Empty<byte>(),
            "oversized" => OversizedLegacy(),
            "not json" => Encoding.UTF8.GetBytes("not json"),
            "array" => Encoding.UTF8.GetBytes("[]"),
            "missing SchemaVersion" => Encoding.UTF8.GetBytes("{\"Appearance\":\"Dark\"}"),
            "string SchemaVersion" => Encoding.UTF8.GetBytes("{\"SchemaVersion\":\"2\"}"),
            "negative SchemaVersion" => Encoding.UTF8.GetBytes("{\"SchemaVersion\":-1}"),
            "fractional SchemaVersion" => Encoding.UTF8.GetBytes("{\"SchemaVersion\":2.5}"),
            "depth 33" => Encoding.UTF8.GetBytes("{\"SchemaVersion\":2,\"x\":" + new string('[', 32) + new string(']', 32) + "}"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        WriteLegacy(content);

        var result = await Run();

        Assert.Equal(SettingsMigrationOutcome.Rejected, result.Outcome);
        Assert.False(File.Exists(Destination));
        Assert.Equal(content, File.ReadAllBytes(LegacyFile));
    }

    [Theory]
    [InlineData("junction")]
    [InlineData("directory symlink")]
    [InlineData("file symlink")]
    public async Task RejectsLegacyFileOrDirectoryReparsePoint(string kind)
    {
        var target = Path.Combine(root, "real-legacy");
        if (kind == "file symlink")
        {
            Directory.CreateDirectory(Legacy);
            var realFile = Path.Combine(root, "real.json");
            File.WriteAllBytes(realFile, legacyBytes);
            if (!TryCreateSymlink(LegacyFile, realFile)) return;
            target = realFile;
        }
        else
        {
            Directory.CreateDirectory(target);
            File.WriteAllBytes(Path.Combine(target, LegacySettingsMigration.FileName), legacyBytes);
            if (!CreateDirectoryLink(kind, Legacy, target)) return;
        }

        var result = await Run();

        Assert.Equal(SettingsMigrationOutcome.Rejected, result.Outcome);
        Assert.False(File.Exists(Destination));
        Assert.Equal(legacyBytes, File.ReadAllBytes(kind == "file symlink" ? target : Path.Combine(target, LegacySettingsMigration.FileName)));
    }

    [Theory]
    [InlineData("junction")]
    [InlineData("directory symlink")]
    public async Task RejectsDestinationDirectoryReparsePoint(string kind)
    {
        var realSettings = Path.Combine(root, "real-settings");
        WriteLegacy(legacyBytes);
        if (!CreateDirectoryLink(kind, Settings, realSettings)) return;

        var result = await Run();

        Assert.Equal(SettingsMigrationOutcome.Rejected, result.Outcome);
        Assert.Empty(Directory.GetFileSystemEntries(realSettings));
        Assert.Equal(legacyBytes, File.ReadAllBytes(LegacyFile));
    }

    [Fact]
    public async Task ConcurrentRunsCopyExactlyOnce()
    {
        WriteLegacy(legacyBytes);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Run())));

        Assert.Equal(1, results.Count(r => r.Outcome == SettingsMigrationOutcome.Copied));
        Assert.All(results, r => Assert.Contains(r.Outcome,
            new[] { SettingsMigrationOutcome.Copied, SettingsMigrationOutcome.AlreadyPresent, SettingsMigrationOutcome.Busy }));
        Assert.Equal(legacyBytes, File.ReadAllBytes(Destination));
    }

    [Fact]
    public async Task HeldSaveLockYieldsBusyWithoutWriting()
    {
        WriteLegacy(legacyBytes);
        using var held = HoldLock();

        var result = await Run();

        Assert.Equal(SettingsMigrationOutcome.Busy, result.Outcome);
        Assert.False(File.Exists(Destination));
        Assert.Equal(legacyBytes, File.ReadAllBytes(LegacyFile));
    }

    [Theory]
    [InlineData("{\"Appearance\":\"Dark\",\"SchemaVersion\":2}", null, false, SettingsMigrationOutcome.Copied)]
    [InlineData("{\"SchemaVersion\":2}", "{\"SchemaVersion\":2}", false, SettingsMigrationOutcome.AlreadyPresent)]
    [InlineData("not json", null, false, SettingsMigrationOutcome.Rejected)]
    [InlineData(null, null, false, SettingsMigrationOutcome.NoLegacy)]
    [InlineData("{\"SchemaVersion\":2}", null, true, SettingsMigrationOutcome.Busy)]
    public async Task NoTempFilesRemainAfterAnyOutcome(
        string? legacyText, string? destinationText, bool holdLock, SettingsMigrationOutcome expected)
    {
        if (legacyText is not null) WriteLegacy(Encoding.UTF8.GetBytes(legacyText));
        if (destinationText is not null)
        {
            Directory.CreateDirectory(Settings);
            File.WriteAllText(Destination, destinationText);
        }
        using var held = holdLock ? HoldLock() : null;

        var result = await Run();

        Assert.Equal(expected, result.Outcome);
        Assert.Empty(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DecoratorMigratesOnceBeforeFirstLoadOrSave()
    {
        var events = new List<string>();
        var inner = new RecordingSettingsStore(events);
        var store = new MigratingSettingsStore(inner, _ =>
        {
            events.Add("migrate");
            return Task.FromResult(new SettingsMigrationResult(SettingsMigrationOutcome.Copied));
        });

        await store.SaveAsync(new AppSettings(Appearance.Dark), CancellationToken.None);
        await store.LoadAsync(CancellationToken.None);
        await store.SaveAsync(new AppSettings(), CancellationToken.None);
        await store.LoadAsync(CancellationToken.None);

        Assert.Equal(expectedDecoratorEvents, events);
    }

    [Theory]
    [InlineData(SettingsMigrationOutcome.NoLegacy, false)]
    [InlineData(SettingsMigrationOutcome.AlreadyPresent, false)]
    [InlineData(SettingsMigrationOutcome.Copied, false)]
    [InlineData(SettingsMigrationOutcome.Rejected, true)]
    [InlineData(SettingsMigrationOutcome.Failed, true)]
    [InlineData(SettingsMigrationOutcome.Busy, true)]
    public async Task DecoratorReportsRejectedFailedBusyOnly(SettingsMigrationOutcome outcome, bool reported)
    {
        var migration = new SettingsMigrationResult(outcome, 5);
        var reports = new List<SettingsMigrationResult>();
        var store = new MigratingSettingsStore(new RecordingSettingsStore([]), _ => Task.FromResult(migration), reports.Add);

        await store.LoadAsync(CancellationToken.None);

        Assert.Equal(reported ? new[] { migration } : Array.Empty<SettingsMigrationResult>(), reports);
    }

    [Fact]
    public async Task DecoratorReportsThrownMigrationAsFailed()
    {
        var reports = new List<SettingsMigrationResult>();
        var store = new MigratingSettingsStore(new RecordingSettingsStore([]),
            _ => throw new IOException("boom", unchecked((int)0x80070005)), reports.Add);

        await store.LoadAsync(CancellationToken.None);

        var report = Assert.Single(reports);
        Assert.Equal(SettingsMigrationOutcome.Failed, report.Outcome);
        Assert.Equal(unchecked((int)0x80070005), report.HResult);
    }

    [Fact]
    public async Task CanceledMigrationIsRetried()
    {
        var calls = 0;
        var events = new List<string>();
        var store = new MigratingSettingsStore(new RecordingSettingsStore(events), async ct =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                await Task.Delay(Timeout.Infinite, ct);
            return new SettingsMigrationResult(SettingsMigrationOutcome.Copied);
        });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.LoadAsync(cancellation.Token));
        await store.LoadAsync(CancellationToken.None);

        Assert.Equal(2, calls);
        Assert.Equal(expectedRetryEvents, events);
    }

    [Fact]
    public async Task RunAsyncPropagatesCancellation()
    {
        WriteLegacy(legacyBytes);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(cancellation.Token));

        Assert.False(File.Exists(Destination));
    }

    private static byte[] OversizedLegacy()
    {
        const string prefix = "{\"SchemaVersion\":2,\"pad\":\"";
        const string suffix = "\"}";
        var padding = new string('a', LegacySettingsMigration.MaxLegacyBytes + 1 - prefix.Length - suffix.Length);
        return Encoding.UTF8.GetBytes(prefix + padding + suffix);
    }

    private void WriteLegacy(byte[] bytes)
    {
        Directory.CreateDirectory(Legacy);
        File.WriteAllBytes(LegacyFile, bytes);
        File.SetLastWriteTimeUtc(LegacyFile, legacyWriteTime);
    }

    private Task<SettingsMigrationResult> Run(CancellationToken cancellationToken = default) =>
        LegacySettingsMigration.RunAsync(Legacy, Settings, cancellationToken);

    private FileStream HoldLock()
    {
        Directory.CreateDirectory(Settings);
        return new FileStream(Path.Combine(Settings, LegacySettingsMigration.FileName + ".lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private bool CreateDirectoryLink(string kind, string link, string target)
    {
        Directory.CreateDirectory(target);
        if (kind != "junction")
            return TryCreateSymlink(link, target);

        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "/c", "mklink", "/J", link, target },
        })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        links.Add(link);
        return true;
    }

    private bool TryCreateSymlink(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Console.WriteLine($"SKIPPED symlink fixture (no privilege): {e.GetType().Name}: {e.Message}");
            return false;
        }
        links.Add(link);
        return true;
    }

    private sealed class RecordingSettingsStore(List<string> events) : ISettingsStore
    {
        public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken)
        {
            events.Add("load");
            return Task.FromResult(new SettingsLoadResult(new AppSettings()));
        }

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
        {
            events.Add("save");
            return Task.CompletedTask;
        }
    }
}
