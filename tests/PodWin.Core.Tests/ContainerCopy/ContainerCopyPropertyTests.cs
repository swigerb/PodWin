using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using PodWin.Core.ContainerCopy;
using Xunit.Abstractions;

namespace PodWin.Core.Tests;

// Randomized properties of the copy engine: what a copy does while another program changes the folders around it, with
// real temporary folders, junctions, symbolic links, fakes and two harmless PowerShell children. The seeds are fixed, so a
// failure repeats, and the counts are small, so that the set takes about ten seconds. PODWIN_COPY_SEED and
// PODWIN_COPY_ITERATIONS run other seeds and more of them when a change to the engine needs a longer look.
[SupportedOSPlatform("windows")]
public sealed class ContainerCopyPropertyTests(ITestOutputHelper output)
{
    private static readonly int baseSeed =
        int.TryParse(Environment.GetEnvironmentVariable("PODWIN_COPY_SEED"), out var seed) ? seed : 1_780_615_894;
    private static readonly int iterations =
        int.TryParse(Environment.GetEnvironmentVariable("PODWIN_COPY_ITERATIONS"), out var count) ? count : 12;
    private const string alphabet = "abcdefghijklmnopqrstuvwxyz0123456789_-";
    private static readonly string[] extras = ["", "", "", "", "é", "日本", "e\u0301"];

    private enum Effect { None, Blocked, Changed }

    private sealed record Item(string Name, bool IsFolder, byte[] Data);

    private static string PowerShell => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

    // ---------------------------------------------------------------------------------------------------------------
    // Property 1 and 2: a copy out writes only below the chosen folder, never follows a link, and a completed result is
    // exactly the stream: same names and bytes, no link, every file marked.

    [Fact]
    public async Task CopyOutWithRandomInterferenceNeverWritesOutsideAndCompletesOnlyWithTheExactTree()
    {
        var tally = new Dictionary<string, int>();
        for (var run = 0; run < iterations; run++)
        {
            var seed = baseSeed + run;
            var random = new Random(seed);
            using var folder = new CopyTestFolder();
            var outside = MakeOutside(folder);
            var outsideBefore = Tree(outside);
            File.WriteAllText(Path.Combine(folder.Target, "existing.txt"), "mine");
            var single = random.Next(5) == 0;
            var top = single ? "data.bin" : "data";
            var clash = random.Next(4) == 0;
            if (clash)
            {
                if (single)
                    File.WriteAllText(Path.Combine(folder.Target, top), "old");
                else
                {
                    Directory.CreateDirectory(Path.Combine(folder.Target, top));
                    File.WriteAllText(Path.Combine(folder.Target, top, "old.txt"), "old");
                }
            }
            var targetBefore = Tree(folder.Target);

            var items = single ? [new Item(top, false, RandomBytes(random, 3000))] : RandomTree(random, top);
            var entries = Emit(random, items, top, single);
            var kind = random.Next(10);
            var boundary = random.Next(entries.Count + 1);
            var effect = Effect.None;
            var what = "none";

            IEnumerable<TarFixtureEntry> Stream()
            {
                for (var index = 0; index <= entries.Count; index++)
                {
                    if (index == boundary)
                        (effect, what) = InterfereOut(random, kind, folder.Target, outside);
                    if (index < entries.Count)
                        yield return entries[index].Entry;
                }
            }

            var answer = single && random.Next(2) == 0 ? ContainerCopyClashChoice.Replace : ContainerCopyClashChoice.KeepBoth;
            using var watch = Watch(outside);
            var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => TarFixtures.Lazy(Stream()) })
                .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/" + top), (_, _) => Task.FromResult(answer), null,
                    CancellationToken.None);
            await Task.Delay(50);

            var facts = $"seed={seed} kind={kind} what={what} effect={effect} boundary={boundary}/{entries.Count} " +
                $"status={result.Status} refusal={result.Refusal} cleanup={result.Cleanup?.Succeeded} single={single} clash={clash} " +
                $"answer={answer} access={!result.AccessNotRestored} entries=[{string.Join(" | ", entries.Select(entry => (entry.IsFolder ? "D " : "F ") + entry.Name + (entry.IsFolder ? "" : ":" + entry.Data.Length)))}]";
            tally[$"{effect}/{result.Status}"] = tally.GetValueOrDefault($"{effect}/{result.Status}") + 1;
            Assert.True(watch.IsEmpty, facts + " outside events: " + string.Join(", ", watch));
            Assert.Equal(outsideBefore, Tree(outside));
            var leftovers = Directory.GetDirectories(folder.Target, StagingFolder.NamePrefix + "*");
            if (result.Cleanup is { Succeeded: false } cleanup)
                Assert.True(leftovers.Length == 1 && leftovers[0] == cleanup.Path, facts);
            else
                Assert.True(leftovers.Length == 0, facts + " leftover " + string.Join(",", leftovers));

            if (effect == Effect.Changed)
                Assert.True(result.Status != ContainerCopyStatus.Completed, facts);
            else
                // A copy that nobody changed completes. A program that holds a file for a moment only delays the move.
                Assert.True(result.Status == ContainerCopyStatus.Completed, facts);

            if (result.Status == ContainerCopyStatus.Completed)
            {
                var landed = Path.GetFileName(result.FinalPath!);
                var expected = Expected(entries, top, landed);
                var actual = Tree(folder.Target).Where(line => line.StartsWith(landed, StringComparison.Ordinal) &&
                    (line.Length == landed.Length || line[landed.Length] is '/' or ':')).ToList();
                Assert.True(expected.SequenceEqual(actual), facts + "\nexpected " + string.Join(" | ", expected) + "\nactual " + string.Join(" | ", actual));
                AssertMarked(Path.Combine(folder.Target, landed), facts);
                if (!clash || answer == ContainerCopyClashChoice.KeepBoth)
                    Assert.True(targetBefore.All(line => Tree(folder.Target).Contains(line)), facts + " a file that was there changed");
            }
            else
            {
                Assert.True(targetBefore.SequenceEqual(Tree(folder.Target).Where(line => !line.StartsWith(StagingFolder.NamePrefix, StringComparison.Ordinal))), facts);
            }
        }
        output.WriteLine($"seed {baseSeed}, {iterations} runs: " + string.Join(", ", tally.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}")));
    }

    private static (Effect, string) InterfereOut(Random random, int kind, string target, string outside)
    {
        var staging = Directory.GetDirectories(target, StagingFolder.NamePrefix + "*").Single();
        var folders = Folders(staging);
        var files = Files(staging);
        try
        {
            switch (kind)
            {
                case 1 when folders.Count > 0:
                {
                    var victim = folders[random.Next(folders.Count)];
                    if (!TryMove(victim, victim + "~away"))
                        return (Effect.Blocked, "move+junction " + Rel(staging, victim));
                    PrivateSessionStorageTests.CreateJunction(victim, outside);
                    return (Effect.Changed, "move+junction " + Rel(staging, victim));
                }
                case 2:
                {
                    var empty = folders.Where(path => !Directory.EnumerateFileSystemEntries(path).Any()).ToList();
                    if (empty.Count == 0)
                        return (Effect.None, "no empty folder");
                    var victim = empty[random.Next(empty.Count)];
                    try
                    {
                        FolderSwap.ConvertToJunctionInPlace(victim, outside);
                    }
                    catch (Exception)
                    {
                        return (Effect.Blocked, "junction in place refused " + Rel(staging, victim));
                    }
                    return (Effect.Changed, "junction in place " + Rel(staging, victim));
                }
                case 3 when folders.Count > 0:
                {
                    var into = folders[random.Next(folders.Count)];
                    File.WriteAllText(Path.Combine(into, "zz-added.txt"), "added");
                    return (Effect.Changed, "file added in " + Rel(staging, into));
                }
                case 3:
                    File.WriteAllText(Path.Combine(staging, "zz-added.txt"), "added");
                    // Not in the copied tree, so it never moves; the cleanup removes it.
                    return (Effect.None, "file added in the staging folder");
                case 4 when folders.Count > 0:
                {
                    var into = folders[random.Next(folders.Count)];
                    PrivateSessionStorageTests.CreateJunction(Path.Combine(into, "#link"), outside);
                    return (Effect.Changed, "junction added in " + Rel(staging, into));
                }
                case 5 when files.Count > 0:
                {
                    var victim = files[random.Next(files.Count)];
                    File.Delete(victim);
                    return (Effect.Changed, "file deleted " + Rel(staging, victim));
                }
                case 6:
                    return TryMove(staging, staging + "~away") ? (Effect.Changed, "staging moved") : (Effect.Blocked, "staging move");
                case 7:
                    return TryMove(target, target + "~away") ? (Effect.Changed, "target moved") : (Effect.Blocked, "target move");
                case 8 when folders.Count > 0:
                {
                    var full = folders.Where(path => Directory.EnumerateFileSystemEntries(path).Any()).ToList();
                    if (full.Count == 0)
                        return (Effect.None, "no full folder");
                    var victim = full[random.Next(full.Count)];
                    try
                    {
                        FolderSwap.ConvertToJunctionInPlace(victim, outside);
                    }
                    catch (Exception)
                    {
                        return (Effect.Blocked, "junction in place on a full folder");
                    }
                    return (Effect.Changed, "junction in place on a full folder " + Rel(staging, victim));
                }
                case 9 when files.Count > 0:
                {
                    var victim = files[random.Next(files.Count)];
                    var bytes = File.ReadAllBytes(victim);
                    File.Delete(victim);
                    File.WriteAllBytes(victim, bytes);
                    return (Effect.Changed, "file exchanged " + Rel(staging, victim));
                }
                default:
                    return (Effect.None, "none");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (Effect.Blocked, $"kind {kind} blocked: {exception.GetType().Name}");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Property 5: a copy in plans and reads only what is below the source, whatever changes during the walk and after it.

    [Fact]
    public async Task CopyInWithRandomInterferenceNeverPlansOrSendsAnythingFromOutside()
    {
        var tally = new Dictionary<string, int>();
        for (var run = 0; run < iterations; run++)
        {
            var seed = baseSeed + 10_000 + run;
            var random = new Random(seed);
            using var source = new UploadSource();
            var secret = "SECRET-" + Guid.NewGuid().ToString("N");
            var outside = Path.Combine(source.Root, "outside");
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(outside, "secret.txt"), secret);
            var tree = RandomTree(random, "src");
            foreach (var item in tree)
            {
                var path = Path.Combine(source.Root, item.Name.Replace('/', '\\'));
                if (item.IsFolder)
                    Directory.CreateDirectory(path);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path, item.Data);
                }
            }

            // Outside gets files with the names and sizes of the source files, and secret content.
            foreach (var item in tree.Where(item => !item.IsFolder))
            {
                var mirror = Path.Combine(outside, "mirror", item.Name.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(mirror)!);
                File.WriteAllBytes(mirror, SecretOfSize(secret, item.Data.Length));
            }

            var outsideIds = Directory.EnumerateFileSystemEntries(outside, "*", SearchOption.AllDirectories)
                .Select(IdentityOf).ToHashSet();
            var kind = random.Next(6);
            var hookAt = random.Next(1, 3 * (tree.Count + 2));
            var calls = 0;
            var what = "none";
            void Hook(string path)
            {
                if (++calls != hookAt)
                    return;
                try
                {
                    what = InterfereIn(random, kind, source.Folder, outside);
                }
                catch (Exception exception)
                {
                    what = $"kind {kind} failed: {exception.GetType().Name}";
                }
            }

            ContainerUploadPlan? plan = null;
            string outcome;
            try
            {
                plan = ContainerUploadPlanner.Plan(
                    source.Folder, PodWinStorageGuard.None, null, new WalkHooks(Hook, Hook, Hook), CancellationToken.None);
                outcome = "planned";
            }
            catch (ContainerUploadRefusedException refusal)
            {
                outcome = "plan refused " + refusal.Reason;
            }

            var facts = $"seed={seed} kind={kind} hookAt={hookAt} calls={calls} what={what} outcome={outcome}";
            if (plan is not null)
            {
                Assert.True(plan.Entries.All(entry => !outsideIds.Contains(entry.Identity)), facts + " a planned entry is outside");
                // A second change after the plan, before the files are read.
                var late = random.Next(3);
                if (late > 0)
                    what += " / late: " + InterfereLate(random, late, source.Folder, outside);
                using var tar = new MemoryStream();
                try
                {
                    await ContainerUploadWriter.WriteAsync(plan, tar, null, null, CancellationToken.None);
                    outcome += ", sent";
                }
                catch (ContainerUploadRefusedException refusal)
                {
                    outcome += ", send refused " + refusal.Reason;
                }
                facts = $"seed={seed} kind={kind} hookAt={hookAt} what={what} outcome={outcome}";
                Assert.True(Encoding.ASCII.GetString(tar.ToArray()).IndexOf(secret, StringComparison.Ordinal) < 0, facts + " secret bytes were sent");
            }
            var key = outcome.Split(' ')[0] + (outcome.Contains("refused", StringComparison.Ordinal) ? "/refused" : "/ok");
            tally[key] = tally.GetValueOrDefault(key) + 1;
            ClearReadOnly(source.Root);
        }
        output.WriteLine($"seed {baseSeed}, {iterations} runs: " + string.Join(", ", tally.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}")));
    }

    private static string InterfereIn(Random random, int kind, string source, string outside)
    {
        var folders = Folders(source);
        var files = Files(source);
        try
        {
            switch (kind)
            {
                case 1 when folders.Count > 0:
                {
                    var victim = folders[random.Next(folders.Count)];
                    if (!TryMove(victim, victim + "~away"))
                        return "blocked move " + Rel(source, victim);
                    PrivateSessionStorageTests.CreateJunction(victim, outside);
                    return "move+junction " + Rel(source, victim);
                }
                case 2:
                {
                    var empty = folders.Where(path => !Directory.EnumerateFileSystemEntries(path).Any()).ToList();
                    if (empty.Count == 0)
                        return "no empty folder";
                    var victim = empty[random.Next(empty.Count)];
                    FolderSwap.ConvertToJunctionInPlace(victim, outside);
                    return "junction in place " + Rel(source, victim);
                }
                case 3 when files.Count > 0:
                {
                    var victim = files[random.Next(files.Count)];
                    File.Delete(victim);
                    PrivateSessionStorageTests.CreateJunction(victim, outside);
                    return "file became junction " + Rel(source, victim);
                }
                case 4:
                    File.WriteAllText(Path.Combine(folders.Count > 0 ? folders[random.Next(folders.Count)] : source, "zz-new.txt"), "new");
                    return "file added";
                case 5 when files.Count > 0:
                {
                    var victim = files[random.Next(files.Count)];
                    File.Delete(victim);
                    return "file deleted " + Rel(source, victim);
                }
                default:
                    return "none";
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"kind {kind} blocked: {exception.GetType().Name}";
        }
    }

    // After the plan: a folder of the source leads to a copy outside whose files have the same names and sizes.
    private static string InterfereLate(Random random, int kind, string source, string outside)
    {
        var folders = Folders(source);
        try
        {
            if (kind == 1 && folders.Count > 0)
            {
                var victim = folders[random.Next(folders.Count)];
                var mirror = Path.Combine(outside, "mirror", "src", Path.GetRelativePath(source, victim));
                if (!Directory.Exists(mirror) || !TryMove(victim, victim + "~late"))
                    return "no late swap";
                PrivateSessionStorageTests.CreateJunction(victim, mirror);
                return "folder now leads outside " + Rel(source, victim);
            }

            var files = Files(source);
            if (files.Count == 0)
                return "no file";
            var file = files[random.Next(files.Count)];
            var size = new FileInfo(file).Length;
            File.Delete(file);
            File.WriteAllBytes(file, SecretOfSize(File.ReadAllText(Path.Combine(outside, "secret.txt")), (int)size));
            return "file exchanged for secret of the same size " + Rel(source, file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "late blocked: " + exception.GetType().Name;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Properties 2 and 9: cleanup never follows a link, and says "removed" only when the folder is really gone.

    [Fact]
    public async Task CleanupOfRandomTreesNeverTouchesOutsideAndSaysRemovedOnlyWhenItIsGone()
    {
        var tally = new Dictionary<string, int>();
        for (var run = 0; run < iterations / 2; run++)
        {
            var seed = baseSeed + 20_000 + run;
            var random = new Random(seed);
            using var folder = new CopyTestFolder();
            var outside = MakeOutside(folder);
            var outsideBefore = Tree(outside);
            using var target = PinnedFolder.OpenResolved(folder.Target);
            var staging = StagingFolder.Create(target, folder.Target);
            FileStream? holder = null;
            var links = new List<string>();
            try
            {
                foreach (var item in RandomTree(random, "t"))
                {
                    var path = Path.Combine(staging.Path, item.Name.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    if (item.IsFolder)
                    {
                        Directory.CreateDirectory(path);
                        if (random.Next(3) == 0)
                            links.Add(Path.Combine(path, "#link"));
                    }
                    else
                    {
                        File.WriteAllBytes(path, item.Data);
                        if (random.Next(4) == 0)
                            File.SetAttributes(path, FileAttributes.ReadOnly);
                    }
                }
                foreach (var link in links)
                    PrivateSessionStorageTests.CreateJunction(link, random.Next(2) == 0 ? outside : Path.Combine(outside, "deep"));
                var files = Files(staging.Path);
                var holdFor = files.Count > 0 && random.Next(3) == 0 ? random.Next(1, 8) : 0;
                if (holdFor > 0)
                    holder = new FileStream(files[random.Next(files.Count)], FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var swapFirst = random.Next(3) == 0;
                var attempts = 0;
                var disk = new ContainerCopyDisk
                {
                    BeforeRemoveFolder = _ =>
                    {
                        attempts++;
                        if (attempts == 1 && swapFirst)
                        {
                            var candidates = Folders(staging.Path);
                            if (candidates.Count > 0)
                            {
                                var victim = candidates[random.Next(candidates.Count)];
                                if (TryMove(victim, victim + "~x"))
                                    PrivateSessionStorageTests.CreateJunction(victim, outside);
                            }
                        }
                        if (attempts > holdFor)
                        {
                            holder?.Dispose();
                            holder = null;
                        }
                    }
                };

                using var watch = Watch(outside);
                var cleanup = await staging.RemoveAsync(disk);
                staging.Dispose();
                holder?.Dispose();
                await Task.Delay(50);
                var facts = $"seed={seed} holdFor={holdFor} swapFirst={swapFirst} attempts={attempts} cleanup={cleanup.Succeeded}";
                tally[$"hold{(holdFor > 4 ? "Long" : holdFor > 0 ? "Short" : "None")}/{cleanup.Succeeded}"] =
                    tally.GetValueOrDefault($"hold{(holdFor > 4 ? "Long" : holdFor > 0 ? "Short" : "None")}/{cleanup.Succeeded}") + 1;
                Assert.True(watch.IsEmpty, facts + " outside events: " + string.Join(", ", watch));
                Assert.Equal(outsideBefore, Tree(outside));
                if (cleanup.Succeeded)
                    Assert.False(Directory.Exists(staging.Path), facts + " said removed, but it is there");
                else
                    Assert.True(cleanup.Path == staging.Path && Directory.Exists(staging.Path), facts + " said not removed, but it is gone or the path is wrong");
            }
            finally
            {
                holder?.Dispose();
                staging.Dispose();
                ClearReadOnly(folder.Root);
            }
        }
        output.WriteLine($"seed {baseSeed}, {iterations / 2} runs: " + string.Join(", ", tally.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}")));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Property 4: on a drive that keeps the mark, no file of a completed copy is without it, however often writing it fails.

    [Fact]
    public async Task MarkFailuresAtRandomNeverLeaveAnUnmarkedFileInACompletedCopy()
    {
        for (var run = 0; run < iterations / 2; run++)
        {
            var seed = baseSeed + 30_000 + run;
            var random = new Random(seed);
            using var folder = new CopyTestFolder();
            var items = RandomTree(random, "data");
            var entries = Emit(random, items, "data", single: false);
            // Each file fails to take the mark k times (mostly 0), then takes the real one.
            var planned = new ConcurrentDictionary<string, int>();
            var seen = new ConcurrentDictionary<string, int>();
            var disk = new ContainerCopyDisk
            {
                WriteMark = (handle, path) =>
                {
                    var failuresFor = planned.GetOrAdd(path, _ => random.Next(4) == 0 ? random.Next(1, 6) : 0);
                    return seen.AddOrUpdate(path, 1, (_, value) => value + 1) > failuresFor && MarkOfTheWeb.TryApply(handle, path);
                }
            };
            var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => TarFixtures.Lazy(entries.Select(entry => entry.Entry)) }, disk)
                .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data"), (_, _) => Task.FromResult(ContainerCopyClashChoice.Cancel), null, CancellationToken.None);
            var facts = $"seed={seed} status={result.Status} refusal={result.Refusal} planned={string.Join(",", planned.Values)}";
            if (planned.Values.Any(value => value > 3))
            {
                Assert.True(result.Refusal == ContainerCopyRefusal.MarkNotSaved, facts);
                Assert.True(result.Cleanup is { Succeeded: true }, facts);
                Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
            }
            else
            {
                Assert.True(result.Status == ContainerCopyStatus.Completed, facts);
                AssertMarked(Path.Combine(folder.Target, "data"), facts);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Property 9 and "nothing hangs": a cut, canceled, stalled or failed copy out ends quickly and leaves the folder as it was.

    [Fact]
    public async Task CopyOutThatIsCutCanceledStalledOrFailedEndsInTimeAndLeavesTheFolderAsItWas()
    {
        var tally = new Dictionary<string, int>();
        for (var run = 0; run < iterations; run++)
        {
            var seed = baseSeed + 40_000 + run;
            var random = new Random(seed);
            using var folder = new CopyTestFolder();
            File.WriteAllText(Path.Combine(folder.Target, "existing.txt"), "mine");
            var before = Tree(folder.Target);
            var tar = TarFixtures.Build(Emit(random, RandomTree(random, "data"), "data", single: false).Select(entry => entry.Entry));
            var offset = random.Next(tar.Length);
            var scenario = random.Next(4);
            using var cancel = new CancellationTokenSource();
            var process = new FakeCopyProcess();
            switch (scenario)
            {
                case 0:
                    process.Output = () => new MemoryStream(TarFixtures.CutOff(tar, offset));
                    process.ExitCode = random.Next(2);
                    break;
                case 1:
                    process.Output = () => new CancelAtStream(tar, offset, cancel, cancel.Token);
                    break;
                case 2:
                    process.Output = () => new StallingStream(TarFixtures.CutOff(tar, offset));
                    cancel.CancelAfter(random.Next(50, 400));
                    break;
                default:
                    process.Output = () => new MemoryStream(tar);
                    process.ExitCode = 1;
                    break;
            }

            var started = Stopwatch.StartNew();
            var copy = new ContainerFileDownloader(process).DownloadAsync(
                CopyTestSession.Download(folder.Target, "/srv/data"), (_, _) => Task.FromResult(ContainerCopyClashChoice.KeepBoth), null, cancel.Token);
            var facts = $"seed={seed} scenario={scenario} offset={offset}/{tar.Length}";
            var result = await EndsInTime(copy, facts);
            facts += $" status={result.Status} refusal={result.Refusal} ms={started.ElapsedMilliseconds}";
            tally[$"{scenario}/{result.Status}"] = tally.GetValueOrDefault($"{scenario}/{result.Status}") + 1;
            Assert.True(result.Status != ContainerCopyStatus.Completed, facts);
            Assert.True(result.Cleanup is null or { Succeeded: true }, facts);
            Assert.Equal(before, Tree(folder.Target));
        }
        output.WriteLine($"seed {baseSeed}, {iterations} runs: " + string.Join(", ", tally.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}")));
    }

    [Fact]
    public async Task CopyInThatIsCanceledStalledOrCutEndsInTimeAndSaysWhetherAndWhichFilesMayBeThere()
    {
        var tally = new Dictionary<string, int>();
        for (var run = 0; run < iterations / 2; run++)
        {
            var seed = baseSeed + 50_000 + run;
            var random = new Random(seed);
            using var source = new UploadSource();
            foreach (var item in RandomTree(random, "src").Where(item => !item.IsFolder))
                source.Write(item.Name["src/".Length..].Replace('/', '\\'), item.Data);
            var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);
            using var cancel = new CancellationTokenSource();
            var length = ContainerUploadArchive.LengthOf(plan);
            var taken = random.NextInt64(0, length + 1);
            // The ways that WSLc ends a copy: the person cancels after it took some bytes, it stops taking and the copy is
            // canceled later, or it fails after it took some.
            var scenario = random.Next(3);
            var process = new FakeCopyProcess { TakeBytes = taken };
            switch (scenario)
            {
                case 0:
                    process.WaitsForCancel = true;
                    process.AfterTaking = () => cancel.CancelAsync();
                    break;
                case 1:
                    process.WaitsForCancel = true;
                    cancel.CancelAfter(random.Next(50, 400));
                    break;
                default:
                    process.ExitCode = 1;
                    break;
            }

            var upload = new ContainerFileUploader(process, privateFolder: source.PrivateFolder).UploadAsync(
                new ContainerUploadRequest(CopyTestSession.Session, CopyTestSession.ContainerId, "/home", plan, CopyTestSession.Capabilities),
                null, cancel.Token);
            var facts = $"seed={seed} scenario={scenario} taken={taken}/{length}";
            var result = await EndsInTime(upload, facts);
            facts += $" status={result.Status} partial={result.PartialCopyMayRemain} entry={result.IncompleteEntry}";

            // WSLc started, so once it ended in any way but "the folder is not there" files may be in the container, and the
            // file that may be cut off is the one whose header was started and whose end was not, by an independent count.
            Assert.Equal(scenario == 2 ? ContainerCopyStatus.Failed : ContainerCopyStatus.Canceled, result.Status);
            Assert.True(result.PartialCopyMayRemain, facts);
            Assert.True(result.IncompleteEntry == ExpectedUnfinished(plan, taken), facts);
            Assert.Empty(source.TemporaryFiles);
            tally[$"{scenario}/{result.Status}"] = tally.GetValueOrDefault($"{scenario}/{result.Status}") + 1;
        }
        output.WriteLine($"seed {baseSeed}, {iterations / 2} runs: " + string.Join(", ", tally.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}")));
    }

    // The file of the plan whose header was at least partly taken and whose data and padding were not all taken, found by adding
    // up the sizes of the entries in order, and not by the layout that the archive recorded.
    private static string? ExpectedUnfinished(ContainerUploadPlan plan, long taken)
    {
        long position = 0;
        foreach (var entry in plan.Entries)
        {
            var header = TarHeaderWriter.Entry(entry.Name, entry.IsFolder, entry.IsFolder ? 0 : entry.Size, entry.ModifiedUnixSeconds).Length;
            var end = position + header + (entry.IsFolder ? 0 : entry.Size + TarHeaderWriter.PaddingFor(entry.Size));
            if (!entry.IsFolder && entry.Size > 0 && position < taken && taken < end)
                return entry.Name;
            position = end;
        }
        return null;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Nothing hangs when a real child stops: a child that sends part of a TAR and then sleeps, and one that never reads.
    // Each child says when it is in that state, so that the cancel comes then and not after a time that depends on the PC.

    [Fact]
    public async Task ARealChildThatStopsSendingEndsOnCancelAndLeavesTheFolderAsItWas()
    {
        using var folder = new CopyTestFolder();
        var prefix = TarFixtures.Build([TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt", "a")], endMarker: false);
        var prefixPath = folder.Combine("prefix.bin");
        var ready = folder.Combine("ready.txt");
        File.WriteAllBytes(prefixPath, prefix);
        var child = new ScriptedProcess(
            $"$o=[Console]::OpenStandardOutput(); $b=[IO.File]::ReadAllBytes('{prefixPath}'); $o.Write($b,0,$b.Length); $o.Flush(); " +
            $"[IO.File]::WriteAllText('{ready}','1'); Start-Sleep -Seconds 120");
        using var cancel = new CancellationTokenSource();
        var started = Stopwatch.StartNew();
        var copy = new ContainerFileDownloader(child).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), (_, _) => Task.FromResult(ContainerCopyClashChoice.Cancel), null, cancel.Token);

        await WaitForFileAsync(ready);
        await cancel.CancelAsync();
        var result = await copy;

        output.WriteLine($"ended {started.ElapsedMilliseconds} ms after the start, status {result.Status}");
        Assert.Equal(ContainerCopyStatus.Canceled, result.Status);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(60));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Target));
        await AssertGoneAsync(child.ProcessId);
    }

    [Fact]
    public async Task ARealChildThatStopsReadingEndsOnCancel()
    {
        using var source = new UploadSource();
        source.Write("big.bin", RandomBytes(new Random(baseSeed), 4 * 1024 * 1024));
        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);
        var ready = Path.Combine(source.Root, "ready.txt");
        var child = new ScriptedProcess($"[IO.File]::WriteAllText('{ready}','1'); Start-Sleep -Seconds 120");
        using var cancel = new CancellationTokenSource();
        var started = Stopwatch.StartNew();
        var copy = new ContainerFileUploader(child, privateFolder: source.PrivateFolder).UploadAsync(
            new ContainerUploadRequest(CopyTestSession.Session, CopyTestSession.ContainerId, "/home", plan, CopyTestSession.Capabilities),
            null, cancel.Token);

        await WaitForFileAsync(ready);
        // The child holds the packed file and never reads it, so the copy is stuck at its start when the cancel comes.
        await Task.Delay(300);
        await cancel.CancelAsync();
        var result = await copy;

        output.WriteLine($"ended {started.ElapsedMilliseconds} ms after the start, status {result.Status}, partial {result.PartialCopyMayRemain}");
        // WSLc had started, so files may be there, and it took nothing, so no file is named.
        Assert.Equal(new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true), result);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(60));
        await AssertGoneAsync(child.ProcessId);
        Assert.Empty(source.TemporaryFiles);
    }

    private static async Task<T> EndsInTime<T>(Task<T> task, string facts)
    {
        try
        {
            return await task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch (TimeoutException)
        {
            throw new Xunit.Sdk.XunitException(facts + " did not end within 20 s");
        }
    }

    private static async Task WaitForFileAsync(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!File.Exists(path))
        {
            Assert.True(DateTime.UtcNow < deadline, "The child process never said that it was ready.");
            await Task.Delay(20);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The reset of the access list after the move: the copy changes the item that it moved, and nothing else.

    [Theory]
    [InlineData("junction")]
    [InlineData("folder symbolic link")]
    [InlineData("file symbolic link")]
    public async Task TheAccessResetAfterTheMoveChangesOnlyTheCopiedItem(string link)
    {
        using var folder = new CopyTestFolder();
        using var identity = WindowsIdentity.GetCurrent();
        var single = link == "file symbolic link";
        var victim = folder.Combine(single ? "victim.txt" : "victim");
        bool Protected() => single
            ? new FileInfo(victim).GetAccessControl().AreAccessRulesProtected
            : new DirectoryInfo(victim).GetAccessControl().AreAccessRulesProtected;
        if (single)
        {
            File.WriteAllText(victim, "v");
            var privateFile = new FileSecurity();
            privateFile.SetAccessRuleProtection(true, false);
            privateFile.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(victim).SetAccessControl(privateFile);
        }
        else
        {
            Directory.CreateDirectory(victim);
            var privateList = new DirectorySecurity();
            privateList.SetAccessRuleProtection(true, false);
            privateList.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(victim).SetAccessControl(privateList);
        }

        var swapped = "no";
        var disk = new ContainerCopyDisk
        {
            RestoreAccess = (path, isFolder) =>
            {
                // Someone who may rename items in the chosen folder puts a link in place of the new item, right then.
                if (TryMoveAny(path, path + "~away"))
                {
                    try
                    {
                        if (link == "junction")
                            PrivateSessionStorageTests.CreateJunction(path, victim);
                        else if (single)
                            File.CreateSymbolicLink(path, victim);
                        else
                            Directory.CreateSymbolicLink(path, victim);
                        swapped = "yes";
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        swapped = "renamed, no link: " + exception.GetType().Name;
                    }
                }
                return InheritedAccess.TryRestore(path, isFolder);
            }
        };
        var tar = single
            ? TarFixtures.Build(TarFixtureEntry.File("data.txt", "a"))
            : TarFixtures.Build(TarFixtureEntry.Directory("data"), TarFixtureEntry.File("data/a.txt", "a"));

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => new MemoryStream(tar) }, disk).DownloadAsync(
            CopyTestSession.Download(folder.Target, single ? "/srv/data.txt" : "/srv/data"), (_, _) => Task.FromResult(ContainerCopyClashChoice.Cancel), null,
            CancellationToken.None);

        output.WriteLine($"{link}: status {result.Status}, access restored {!result.AccessNotRestored}, swap {swapped}, victim protected {Protected()}");
        Assert.True(Protected(), "The reset of the access list reached an item that the copy never wrote.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnItemThatIsHeldWithoutTheRightToDeleteStillTakesTheAccessListOfItsNewFolder(bool isFolder)
    {
        using var folder = new CopyTestFolder();
        using var identity = WindowsIdentity.GetCurrent();
        var marker = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
        var parent = new DirectoryInfo(folder.Target);
        var parentList = parent.GetAccessControl();
        parentList.AddAccessRule(new FileSystemAccessRule(marker, FileSystemRights.ReadData,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        parent.SetAccessControl(parentList);
        string item;
        string inner;
        if (isFolder)
        {
            var privateList = new DirectorySecurity();
            privateList.SetAccessRuleProtection(true, false);
            privateList.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            item = Path.Combine(folder.Target, "moved");
            Directory.CreateDirectory(item);
            new DirectoryInfo(item).SetAccessControl(privateList);
            inner = Path.Combine(item, "a.txt");
            File.WriteAllText(inner, "a");
        }
        else
        {
            item = inner = Path.Combine(folder.Target, "moved.txt");
            File.WriteAllText(item, "a");
            var privateFile = new FileSecurity();
            privateFile.SetAccessRuleProtection(true, false);
            privateFile.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(item).SetAccessControl(privateFile);
        }

        bool restored;
        // The pin that the fix needs: open with data access, shared for reading and writing, not for deleting.
        using (var pin = NativeFiles.OpenOrThrow(item, (isFolder ? NativeFiles.FileListDirectory : 0x1u) | NativeFiles.FileReadAttributes,
            NativeFiles.ShareRead | NativeFiles.ShareWrite, NativeFiles.OpenExisting, NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint))
        {
            Assert.False(TryMoveAny(item, item + "~away"), "A held item could still be renamed.");
            restored = InheritedAccess.TryRestore(item, isFolder);
        }

        Assert.True(restored);
        var rules = new FileInfo(inner).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>();
        Assert.Contains(rules, rule => rule.IdentityReference.Equals(marker) && rule.IsInherited);
    }

    [Fact]
    public void TheInheritanceResetDoesNotFollowAJunctionInsideTheMovedTree()
    {
        using var folder = new CopyTestFolder();
        using var identity = WindowsIdentity.GetCurrent();
        var marker = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
        var parent = new DirectoryInfo(folder.Target);
        var parentList = parent.GetAccessControl();
        parentList.AddAccessRule(new FileSystemAccessRule(marker, FileSystemRights.ReadData,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        parent.SetAccessControl(parentList);
        var moved = Path.Combine(folder.Target, "moved");
        Directory.CreateDirectory(moved);
        var privateList = new DirectorySecurity();
        privateList.SetAccessRuleProtection(true, false);
        privateList.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(moved).SetAccessControl(privateList);
        var victimParent = folder.Combine("victim-parent");
        Directory.CreateDirectory(victimParent);
        new DirectoryInfo(victimParent).SetAccessControl(privateList);
        var victim = Path.Combine(victimParent, "victim");
        Directory.CreateDirectory(victim);
        File.WriteAllText(Path.Combine(victim, "v.txt"), "v");
        PrivateSessionStorageTests.CreateJunction(Path.Combine(moved, "link"), victim);

        Assert.True(InheritedAccess.TryRestore(moved, isFolder: true));

        var rules = new FileInfo(Path.Combine(victim, "v.txt")).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().ToList();
        output.WriteLine("victim file rules: " + string.Join("; ", rules.Select(rule => $"{rule.IdentityReference} {rule.FileSystemRights} inherited={rule.IsInherited}")));
        Assert.DoesNotContain(rules, rule => rule.IdentityReference.Equals(marker));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Decision 4: a copy out into a OneDrive folder works like into any other folder, also when OneDrive turns a file
    // that PodWin wrote into a placeholder before the copy ends.

    [Fact]
    public async Task AStagedFileThatACloudServiceTurnsIntoAPlaceholderDoesNotFailTheCopy()
    {
        using var folder = new CopyTestFolder();

        IEnumerable<TarFixtureEntry> Entries()
        {
            yield return TarFixtureEntry.Directory("data");
            yield return TarFixtureEntry.File("data/a.txt", "alpha");
            // The sync client has uploaded the new file and marks it as a placeholder that is also on this PC.
            FolderSwap.SetReparseTag(Path.Combine(FolderSwap.StagingOf(folder), "data", "a.txt"), 0x9000001A);
            yield return TarFixtureEntry.File("data/b.txt", "beta");
        }

        var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => TarFixtures.Lazy(Entries()) }).DownloadAsync(
            CopyTestSession.Download(folder.Target, "/srv/data"), (_, _) => Task.FromResult(ContainerCopyClashChoice.Cancel), null, CancellationToken.None);

        output.WriteLine($"status {result.Status}, refusal {result.Refusal}");
        Assert.Equal(ContainerCopyStatus.Completed, result.Status);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // A plain copy of a folder, with nothing else changing it, completes. A scanner that looks at a new file for a moment
    // only delays it (ACancelWhile... and AProgramThatHolds... in ContainerFileDownloaderTests hold a file on purpose).

    [Fact]
    public async Task PlainFolderCopiesWithNothingInterferingAllComplete()
    {
        var failed = new List<string>();
        var runs = iterations * 2;
        for (var run = 0; run < runs; run++)
        {
            var seed = baseSeed + 60_000 + run;
            var random = new Random(seed);
            using var folder = new CopyTestFolder();
            var entries = new List<TarFixtureEntry> { TarFixtureEntry.Directory("data") };
            for (var index = 0; index < random.Next(2, 8); index++)
                entries.Add(TarFixtureEntry.File($"data/f{index}.bin", RandomBytes(random, 4000)));
            var result = await new ContainerFileDownloader(new FakeCopyProcess { Output = () => TarFixtures.Lazy(entries) })
                .DownloadAsync(CopyTestSession.Download(folder.Target, "/srv/data"), (_, _) => Task.FromResult(ContainerCopyClashChoice.Cancel), null,
                    CancellationToken.None);
            if (result.Status != ContainerCopyStatus.Completed)
                failed.Add($"seed={seed} {result.Status} {result.Refusal} cleanup={result.Cleanup?.Succeeded}");
        }
        output.WriteLine($"{failed.Count} of {runs} failed: " + string.Join("; ", failed));
        Assert.Empty(failed);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Helpers.

    private static string RandomName(Random random)
    {
        while (true)
        {
            var length = random.Next(1, 13);
            var chars = new char[length];
            for (var index = 0; index < length; index++)
                chars[index] = alphabet[random.Next(alphabet.Length)];
            if (random.Next(4) == 0)
                chars[0] = char.ToUpperInvariant(chars[0]);
            var name = new string(chars) + extras[random.Next(extras.Length)];
            if (ContainerCopyNames.CheckComponent(name, 255) is null)
                return name;
        }
    }

    private static byte[] RandomBytes(Random random, int max)
    {
        var data = new byte[random.Next(0, max)];
        random.NextBytes(data);
        return data;
    }

    private static List<Item> RandomTree(Random random, string top)
    {
        var items = new List<Item>();
        var folders = new List<string> { top };
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { top };
        var count = random.Next(1, 10);
        for (var index = 0; index < count; index++)
        {
            var parent = folders[random.Next(folders.Count)];
            string path;
            do
                path = parent + "/" + RandomName(random);
            while (!taken.Add(path.Normalize(NormalizationForm.FormC)) || !taken.Add(path));
            if (parent.Count(character => character == '/') < 3 && random.Next(3) == 0)
            {
                folders.Add(path);
                items.Add(new Item(path, true, []));
            }
            else
                items.Add(new Item(path, false, RandomBytes(random, 2500)));
        }
        return items;
    }

    private sealed record Emitted(string Name, bool IsFolder, byte[] Data, TarFixtureEntry Entry);

    // The entries of a TAR for the items. A folder is named in the TAR or only implied by the names below it.
    private static List<Emitted> Emit(Random random, List<Item> items, string top, bool single)
    {
        var entries = new List<Emitted>();
        if (!single && random.Next(2) == 0)
            entries.Add(new Emitted(top, true, [], TarFixtureEntry.Directory(top)));
        foreach (var item in items)
        {
            if (item.IsFolder)
            {
                if (random.Next(10) < 7)
                    entries.Add(new Emitted(item.Name, true, [], TarFixtureEntry.Directory(item.Name)));
            }
            else
                entries.Add(new Emitted(item.Name, false, item.Data, TarFixtureEntry.File(item.Name, item.Data)));
        }
        if (entries.Count == 0)
            entries.Add(new Emitted(top, true, [], TarFixtureEntry.Directory(top)));
        return entries;
    }

    // What the chosen folder must hold for a completed copy, in the form of Tree(), under the name that it landed as.
    private static List<string> Expected(List<Emitted> entries, string top, string landed)
    {
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var name = landed + entry.Name[top.Length..];
            var parts = name.Split('/');
            for (var index = 1; index < parts.Length; index++)
                lines.Add(string.Join('/', parts[..index]) + "/");
            lines.Add(entry.IsFolder ? name + "/" : name + ":" + Hash(entry.Data));
        }
        return [.. lines];
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data))[..16];

    // Every item below a folder, without entering links: a link is listed as a link.
    private static List<string> Tree(string root)
    {
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        void Walk(string folder, string relative)
        {
            foreach (var entry in Directory.GetFileSystemEntries(folder))
            {
                var name = relative.Length == 0 ? Path.GetFileName(entry) : relative + "/" + Path.GetFileName(entry);
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    lines.Add(name + " [link]");
                else if ((attributes & FileAttributes.Directory) != 0)
                {
                    lines.Add(name + "/");
                    Walk(entry, name);
                }
                else
                    lines.Add(name + ":" + Hash(File.ReadAllBytes(entry)));
            }
        }
        Walk(root, "");
        return [.. lines];
    }

    private static List<string> Folders(string root)
    {
        var list = new List<string>();
        void Walk(string folder)
        {
            foreach (var entry in Directory.GetDirectories(folder))
            {
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                    continue;
                list.Add(entry);
                Walk(entry);
            }
        }
        Walk(root);
        return list;
    }

    private static List<string> Files(string root) =>
        [.. Folders(root).Prepend(root).SelectMany(Directory.GetFiles)];

    private static string Rel(string root, string path) => Path.GetRelativePath(root, path);

    private static bool TryMove(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryMoveAny(string from, string to)
    {
        try
        {
            if (File.Exists(from))
                File.Move(from, to);
            else
                Directory.Move(from, to);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string MakeOutside(CopyTestFolder folder)
    {
        var outside = folder.Combine("outside");
        Directory.CreateDirectory(Path.Combine(outside, "deep"));
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
        File.WriteAllText(Path.Combine(outside, "deep", "keep2.txt"), "keep2");
        return outside;
    }

    private static byte[] SecretOfSize(string secret, int size)
    {
        var bytes = new byte[size];
        var pattern = Encoding.ASCII.GetBytes(secret);
        for (var index = 0; index < size; index++)
            bytes[index] = pattern[index % pattern.Length];
        return bytes;
    }

    private static SourceIdentity IdentityOf(string path)
    {
        using var handle = NativeFiles.OpenOrThrow(path, NativeFiles.FileReadAttributes, NativeFiles.ShareAll, NativeFiles.OpenExisting,
            NativeFiles.FlagBackupSemantics | NativeFiles.FlagOpenReparsePoint);
        return NativeFiles.Query(handle).Identity;
    }

    private static void AssertMarked(string landed, string facts)
    {
        var files = File.Exists(landed) ? [landed] : Files(landed);
        foreach (var file in files)
        {
            using var mark = new FileStream(@"\\?\" + file + ":Zone.Identifier", FileMode.Open, FileAccess.Read);
            using var reader = new StreamReader(mark);
            Assert.True(reader.ReadToEnd().Contains("ZoneId=3", StringComparison.Ordinal), facts + " no mark on " + file);
        }
    }

    private static void ClearReadOnly(string root)
    {
        try
        {
            foreach (var file in Files(root))
                File.SetAttributes(file, FileAttributes.Normal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static WatchedQueue Watch(string folder) => new(folder);

    private sealed class WatchedQueue : ConcurrentQueue<string>, IDisposable
    {
        private readonly FileSystemWatcher watcher;

        public WatchedQueue(string folder)
        {
            watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size |
                    NotifyFilters.Attributes | NotifyFilters.Security
            };
            watcher.Created += (_, e) => Enqueue("created " + e.Name);
            watcher.Deleted += (_, e) => Enqueue("deleted " + e.Name);
            watcher.Changed += (_, e) => Enqueue("changed " + e.Name);
            watcher.Renamed += (_, e) => Enqueue("renamed " + e.Name);
            watcher.EnableRaisingEvents = true;
        }

        public void Dispose() => watcher.Dispose();
    }

    private static async Task AssertGoneAsync(int processId)
    {
        // The kill that the cancel starts records the process id before it kills, so 0 means that nothing was killed.
        Assert.NotEqual(0, processId);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                if (process.HasExited)
                    return;
            }
            catch (ArgumentException)
            {
                return;
            }
            await Task.Delay(100);
        }
        Assert.Fail("The child process is still running.");
    }

    // Runs WslcCopyProcess against a harmless PowerShell child, with a script instead of the wslc arguments.
    private sealed class ScriptedProcess(string script) : IContainerCopyProcess
    {
        public int ProcessId { get; private set; }

        public Task<ContainerCopyProcessResult> RunAsync(
            IReadOnlyList<string> arguments, ContainerCopyStreams streams, CancellationToken cancellationToken)
        {
            var inner = new WslcCopyProcess(PowerShell)
            {
                KillProcessTree = process =>
                {
                    ProcessId = process.Id;
                    process.Kill(entireProcessTree: true);
                }
            };
            return inner.RunAsync(["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script], streams, cancellationToken);
        }
    }

    // Delivers a TAR and cancels once the reader passed an offset; after that a read fails like a killed pipe.
    private sealed class CancelAtStream(byte[] data, int offset, CancellationTokenSource cancel, CancellationToken token) : Stream
    {
        private int position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset1, int count) => Read(buffer.AsSpan(offset1, count));

        public override int Read(Span<byte> buffer)
        {
            token.ThrowIfCancellationRequested();
            var count = Math.Min(buffer.Length, data.Length - position);
            data.AsSpan(position, count).CopyTo(buffer);
            position += count;
            if (position >= offset)
                cancel.Cancel();
            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override void Flush()
        {
        }

        public override long Seek(long offset1, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset1, int count) => throw new NotSupportedException();
    }
}
