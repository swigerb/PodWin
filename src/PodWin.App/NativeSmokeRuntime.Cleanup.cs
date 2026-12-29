using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.App;

// The cleanup scenario: one session with something unused of every kind. It is a fake that touches nothing. After the first removal
// the container "nightly-report" runs, so the check right before its turn has to skip it. WSLc refuses the image without a name, and
// the volume after it is still removed. An image with two names can't be selected.
internal sealed partial class NativeSmokeRuntime
{
    internal const string CleanupArgument = "--native-smoke-cleanup";
    private static readonly string cleanupUsedImage = "sha256:" + new string('1', 64);
    private static readonly string cleanupUnusedImage = "sha256:" + new string('2', 64);
    private static readonly string cleanupNamedTwiceImage = "sha256:" + new string('3', 64);
    private static readonly string cleanupUnnamedImage = "sha256:" + new string('4', 64);

    private static readonly (string Id, string Name, bool Running, string? Volume)[] cleanupContainers =
    [
        (new string('a', 64), "database", true, "database-files"),
        (new string('b', 64), "import-job", false, null),
        (new string('c', 64), "nightly-report", false, null)
    ];

    private static readonly (string Id, string Repository, string Tag, string Size)[] cleanupImages =
    [
        (cleanupUsedImage, "postgres", "17-alpine", "278 MB"),
        (cleanupUnusedImage, "busybox", "latest", "4 MB"),
        (cleanupNamedTwiceImage, "redis", "7-alpine", "41 MB"),
        (cleanupNamedTwiceImage, "cache", "local", "41 MB"),
        (cleanupUnnamedImage, "<none>", "<none>", "187 MB")
    ];

    private static readonly string[] cleanupVolumes = ["database-files", "old-uploads"];

    private readonly bool cleanupMode = cleanup;
    private readonly HashSet<string> cleanupRemoved = new(StringComparer.Ordinal);

    // Only the exact reads and removals of the scenario. Force, prune and any other target are refused like every command that a
    // fixture doesn't know.
    private CommandResult? CleanupCommand(IReadOnlyList<string> arguments)
    {
        if (arguments.ToArray() is not ["--session", "UI smoke", .. var command])
            return null;
        lock (gate)
        {
            switch (command)
            {
                case ["container", "list", "--all", "--no-trunc", "--format", "json"]:
                    return Read("containers", cleanupContainers.Where(row => !cleanupRemoved.Contains(row.Id)).Select(row => new JsonObject
                    {
                        ["ID"] = row.Id, ["Names"] = row.Name, ["Image"] = "postgres:17-alpine",
                        ["State"] = CleanupRuns(row.Running, row.Name) ? "running" : "exited",
                        ["Status"] = CleanupRuns(row.Running, row.Name) ? "Up 2 minutes" : "Exited (0) 3 days ago", ["Ports"] = ""
                    }));
                case ["image", "list", "--all", "--no-trunc", "--format", "json"]:
                    return Read("images", cleanupImages.Where(row => !cleanupRemoved.Contains(row.Id)).Select(row => new JsonObject
                    {
                        ["ID"] = row.Id, ["Repository"] = row.Repository, ["Tag"] = row.Tag, ["Size"] = row.Size
                    }));
                case ["volume", "list", "--format", "json"]:
                    trace.Add("volumes");
                    return Rows(cleanupVolumes.Where(name => !cleanupRemoved.Contains(name)).Select(name => new JsonObject
                    {
                        ["Availability"] = "N/A", ["Driver"] = "guest", ["Group"] = "N/A", ["Labels"] = "", ["Links"] = "N/A",
                        ["Mountpoint"] = "/synthetic/volumes/" + name, ["Name"] = name, ["Scope"] = "local", ["Size"] = "N/A",
                        ["Status"] = "N/A"
                    }));
                case ["container", "inspect", "--format", "json", .. var ids]
                    when ids.Length > 0 && ids.All(id => cleanupContainers.Any(row => row.Id == id)):
                    trace.Add("inspect");
                    return new(0, new JsonArray([.. ids.Select(id =>
                        (JsonNode)CleanupInspect(cleanupContainers.Single(row => row.Id == id)))]).ToJsonString(), "");
                case ["container", "rm", var id] when cleanupContainers.Any(row => row.Id == id && !row.Running):
                    trace.Add("container-rm:" + id[..12]);
                    cleanupRemoved.Add(id);
                    return new(0, id, "");
                case ["image", "remove", var id, "--no-prune"] when id == cleanupUnusedImage || id == cleanupUnnamedImage:
                    trace.Add("image-remove:" + id[..19]);
                    if (id == cleanupUnnamedImage)
                        return new(1, "", "conflict: synthetic refusal");
                    cleanupRemoved.Add(id);
                    return new(0, "Deleted: " + id, "");
                case ["volume", "remove", "old-uploads"]:
                    trace.Add("volume-remove:old-uploads");
                    cleanupRemoved.Add("old-uploads");
                    return new(0, "", "");
                default:
                    return null;
            }
        }

        CommandResult Read(string entry, IEnumerable<JsonObject> rows)
        {
            Interlocked.Increment(ref inventoryReads);
            trace.Add(entry);
            return Rows(rows);
        }

        static CommandResult Rows(IEnumerable<JsonObject> rows) =>
            new(0, string.Join('\n', rows.Select(row => row.ToJsonString())), "");
    }

    private bool CleanupRuns(bool running, string name) => running || name == "nightly-report" && cleanupRemoved.Count > 0;

    private JsonObject CleanupInspect((string Id, string Name, bool Running, string? Volume) row)
    {
        var container = JsonNode.Parse(inspectJson)!.AsArray()[0]!.DeepClone().AsObject();
        var running = CleanupRuns(row.Running, row.Name);
        container["Id"] = row.Id;
        container["Name"] = "/" + row.Name;
        container["State"]!["Status"] = running ? "running" : "exited";
        container["State"]!["Running"] = running;
        container["Mounts"] = row.Volume is null ? new JsonArray() : new JsonArray(new JsonObject
        {
            ["Type"] = "volume", ["Name"] = row.Volume, ["Source"] = "/synthetic/volumes/" + row.Volume,
            ["Destination"] = "/data", ["ReadWrite"] = true
        });
        return container;
    }
}
