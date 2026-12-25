using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.App;

// The listing scenario. It shows the pictures of the Store listing and of the guide, so it stands for one believable PC: the
// session that PodWin made, WSLc 3.1.0, a web server, a database, a cache and a worker with their images, volumes and networks,
// and three agent sandboxes. Every name is one that people know, and nothing in it says "smoke" or "synthetic". Like every
// other scenario it is a fake that touches nothing: the runtime, the folders and the clipboard are in memory.
internal sealed partial class NativeSmokeRuntime
{
    internal const string ListingArgument = "--native-smoke-listing";
    // The newest version of WSLc that PodWin was tested with. The pictures show it everywhere a version is shown.
    internal const string ListingWslcVersion = "3.1.0";
    // A folder that nobody has: the Run form of the database shows where its files would go.
    internal const string ListingFolder = @"C:\Data\postgres";
    // The reading that a snapshot of the resource usage has, so that the first table shows the same values at every launch.
    private const int listingSnapshotReading = 12;

    private sealed record ListingPort(string Key, string HostIp, string HostPort);

    private sealed record ListingMount(string Volume, string Target);

    private sealed record ListingContainer(
        string Name, string Image, bool Running, string Status, string ListedPorts, ListingPort[] Ports,
        string[] Networks, ListingMount[] Mounts, int StartedHoursAgo)
    {
        public string Id => ListingContainerId(Name);

        public bool HasHealthCheck => Status.EndsWith("(healthy)", StringComparison.Ordinal);
    }

    // The five containers of the PC: four run and one has finished. The names sort so that the web server is the first row.
    // The ports that the list shows are the ones that Docker prints: published ones with their address, and the ones that a
    // program only listens on without a host port. A published port is on 127.0.0.1, the only address that Run of PodWin offers.
    private static readonly ListingContainer[] listingContainers =
    [
        new("nginx-web", "nginx:alpine", true, "Up 2 hours (healthy)", "127.0.0.1:8080->80/tcp",
            [new("80/tcp", "127.0.0.1", "8080")], ["app-net"],
            [new("web-content", "/usr/share/nginx/html")], 2),
        new("nightly-backup", "postgres:17-alpine", false, "Exited (0) 3 hours ago", "", [], ["backend"],
            [new("backups", "/backups")], 4),
        new("postgres-db", "postgres:17-alpine", true, "Up 2 hours (healthy)", "5432/tcp",
            [new("5432/tcp", "", "")], ["app-net", "backend"],
            [new("pgdata", "/var/lib/postgresql/data")], 2),
        new("redis-cache", "redis:7-alpine", true, "Up 2 hours (healthy)", "127.0.0.1:6379->6379/tcp",
            [new("6379/tcp", "127.0.0.1", "6379")], ["app-net"],
            [new("redis-data", "/data")], 2),
        new("task-worker", "python:3.13-slim", true, "Up 14 minutes", "9100/tcp",
            [new("9100/tcp", "", "")], ["app-net"], [], 0)
    ];

    private sealed record ListingNetwork(string Name, string Subnet, string Gateway, bool Internal, string[] Members)
    {
        public string Id => ListingNetworkId(Name);
    }

    // The default network, one that the application uses and one that only the database and its backup share.
    private static readonly ListingNetwork[] listingNetworks =
    [
        new("app-net", "172.20.0.0/16", "172.20.0.1", false, ["nginx-web", "postgres-db", "redis-cache", "task-worker"]),
        new("backend", "172.21.0.0/16", "172.21.0.1", true, ["postgres-db"]),
        new("bridge", "172.17.0.0/16", "172.17.0.1", false, [])
    ];

    private sealed record ListingImage(string Repository, string Tag, string Size)
    {
        public string Name => Repository + ":" + Tag;

        public string Id => ListingImageId(Name);
    }

    private static readonly ListingImage[] listingImages =
    [
        new("nginx", "alpine", "62 MB"),
        new("postgres", "17-alpine", "278 MB"),
        new("redis", "7-alpine", "41 MB"),
        new("python", "3.13-slim", "131 MB"),
        new("ubuntu", "24.04", "78 MB"),
        new("alpine", "3.21", "8 MB")
    ];

    private static readonly (string Name, string Size)[] listingVolumes =
    [
        ("backups", "2.4 GB"),
        ("pgdata", "1.2 GB"),
        ("redis-data", "48 MB"),
        ("web-content", "12 MB")
    ];

    // A fixed digest for each name, so that every list and every inspect of a launch agree and two launches look the same.
    private static string ListingHash(string kind, string name) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(kind + ":" + name)));

    internal static string ListingContainerId(string name) => ListingHash("container", name);

    internal static string ListingImageId(string listedName) => "sha256:" + ListingHash("image", listedName);

    private static string ListingNetworkId(string name) => ListingHash("network", name);

    internal static IReadOnlyList<string> ListingContainerNames => [.. listingContainers.Select(container => container.Name)];

    internal static IReadOnlyList<string> ListingImageNames => [.. listingImages.Select(image => image.Name)];

    internal static IReadOnlyList<string> ListingNetworkNames => [.. listingNetworks.Select(network => network.Name)];

    internal static IReadOnlyList<string> ListingVolumeNames => [.. listingVolumes.Select(volume => volume.Name)];

    // The listing scenario stands for a PC of the language of its run, so its dates, times and numbers are written as that
    // language writes them. No other scenario and no journey has this culture: they keep the culture of the PC that runs them.
    internal static CultureInfo? ResolveListingCulture(IReadOnlyList<string> arguments)
    {
        if (!arguments.Contains(ListingArgument, StringComparer.Ordinal))
            return null;
        var language = ResolveLanguageOverride(arguments);
        return language is null || string.Equals(language, PseudoLocaleTag, StringComparison.OrdinalIgnoreCase)
            ? null
            : CultureInfo.GetCultureInfo(language);
    }

    // The exact reads of the session that PodWin made. Anything else is not answered here, so it is refused like every command
    // that a fixture does not know. The session has to be registered first, as in every owned scenario.
    private CommandResult? ListingRead(IReadOnlyList<string> arguments)
    {
        if (arguments.ToArray() is not ["--session", "PodWin", .. var command])
            return null;
        (string Entry, string Output)? read = command switch
        {
            ["container", "list", "--all", "--no-trunc", "--format", "json"] =>
                ("owned:containers", ListingContainerList()),
            ["container", "inspect", "--format", "json", .. var containerIds]
                when containerIds.Length > 0 && containerIds.All(id => ListingFindContainer(id) is not null) =>
                ("owned:container-inspect", ListingContainerInspect(containerIds)),
            ["image", "list", "--all", "--no-trunc", "--format", "json"] => ("owned:images", ListingImageList()),
            ["image", "inspect", "--format", "json", var imageId] when ListingFindImage(imageId) is not null =>
                ("owned:image-inspect", ListingImageInspect(ListingFindImage(imageId)!)),
            ["network", "list", "--no-trunc", "--format", "json"] => ("owned:networks", ListingNetworkList()),
            ["network", "inspect", "--format", "json", .. var networkIds]
                when networkIds.Length > 0 && networkIds.All(id => ListingFindNetwork(id) is not null) =>
                ("owned:network-inspect", ListingNetworkInspect(networkIds)),
            ["volume", "list", "--format", "json"] => ("owned:volumes", ListingVolumeList()),
            ["volume", "inspect", "--format", "json", var volume] when listingVolumes.Any(row => row.Name == volume) =>
                ("owned:volume-inspect", ListingVolumeInspect(volume)),
            _ => null
        };
        if (read is not { } answer)
            return null;
        lock (gate)
        {
            if (!ownedRegistered)
                throw new InvalidOperationException("The synthetic owned session is not registered.");
            trace.Add(answer.Entry);
        }
        return new CommandResult(0, answer.Output, "");
    }

    private static ListingContainer? ListingFindContainer(string id) =>
        Array.Find(listingContainers, container => container.Id == id);

    private static ListingImage? ListingFindImage(string id) =>
        Array.Find(listingImages, image => image.Id == id);

    private static ListingNetwork? ListingFindNetwork(string id) =>
        Array.Find(listingNetworks, network => network.Id == id);

    private static string ListingContainerList() => string.Join('\n', listingContainers.Select(container =>
        new JsonObject
        {
            ["ID"] = container.Id, ["Names"] = container.Name, ["Image"] = container.Image,
            ["State"] = container.Running ? "running" : "exited", ["Status"] = container.Status,
            ["Ports"] = container.ListedPorts
        }.ToJsonString()));

    private static string ListingImageList() => string.Join('\n', listingImages.Select(image =>
        new JsonObject
        {
            ["ID"] = image.Id, ["Repository"] = image.Repository, ["Tag"] = image.Tag, ["Size"] = image.Size
        }.ToJsonString()));

    private static string ListingNetworkList() => string.Join('\n', listingNetworks.Select(network =>
        new JsonObject
        {
            ["ID"] = network.Id, ["Name"] = network.Name, ["CreatedAt"] = "2026-12-20 09:14:31 +0000 UTC",
            ["Driver"] = "bridge", ["Scope"] = "local", ["IPv4"] = "true", ["IPv6"] = "false",
            ["Internal"] = network.Internal ? "true" : "false", ["Labels"] = ""
        }.ToJsonString()));

    private static string ListingVolumeList() => string.Join('\n', listingVolumes.Select(volume =>
        new JsonObject
        {
            ["Availability"] = "N/A", ["Driver"] = "local", ["Group"] = "N/A", ["Labels"] = "", ["Links"] = "N/A",
            ["Mountpoint"] = "/var/lib/wslc/volumes/" + volume.Name, ["Name"] = volume.Name, ["Scope"] = "local",
            ["Size"] = volume.Size, ["Status"] = "N/A"
        }.ToJsonString()));

    private static string ListingVolumeInspect(string name) => new JsonArray(new JsonObject
    {
        ["Name"] = name, ["Driver"] = "local", ["CreatedAt"] = "2026-12-20T09:14:31Z",
        ["Mountpoint"] = "/var/lib/wslc/volumes/" + name, ["Scope"] = "local", ["Options"] = new JsonObject(),
        ["Labels"] = new JsonObject(), ["Status"] = new JsonObject()
    }).ToJsonString();

    private static string ListingImageInspect(ListingImage image) => new JsonArray(new JsonObject
    {
        ["Id"] = image.Id, ["RepoTags"] = new JsonArray((JsonNode)image.Name), ["RepoDigests"] = new JsonArray(),
        ["Parent"] = "", ["Comment"] = "", ["Created"] = "2026-12-02T10:21:08Z", ["Author"] = "",
        ["Architecture"] = "amd64", ["Os"] = "linux", ["Size"] = 62914560,
        ["Metadata"] = new JsonObject { ["LastTagTime"] = "2026-12-20T09:14:31Z" },
        ["Config"] = new JsonObject
        {
            ["Cmd"] = new JsonArray((JsonNode)"/bin/sh"), ["Entrypoint"] = new JsonArray(),
            ["Env"] = new JsonArray((JsonNode)"PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"),
            ["Labels"] = new JsonObject(), ["StopSignal"] = "SIGTERM", ["User"] = "", ["WorkingDir"] = "/"
        },
        ["RootFS"] = new JsonObject
        {
            ["Type"] = "layers", ["Layers"] = new JsonArray((JsonNode)("sha256:" + ListingHash("layer", image.Name)))
        }
    }).ToJsonString();

    private static string ListingContainerInspect(string[] ids)
    {
        var array = new JsonArray();
        foreach (var id in ids)
            array.Add(ListingInspectNode(ListingFindContainer(id)!));
        return array.ToJsonString();
    }

    private static string ListingTime(int hoursAgo) =>
        DateTimeOffset.UtcNow.AddHours(-hoursAgo).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    // The address that a network gives to a member: the first address after the gateway for the first member, and so on.
    private static string ListingAddress(ListingNetwork network, string container)
    {
        var prefix = network.Subnet[..network.Subnet.LastIndexOf('.', network.Subnet.LastIndexOf('/') - 1)];
        return prefix + "." + (Array.IndexOf(network.Members, container) + 2).ToString(CultureInfo.InvariantCulture);
    }

    private static string ListingMac(string address)
    {
        var parts = address.Split('.');
        return "02:42:" + string.Join(':', parts.Select(part =>
            int.Parse(part, CultureInfo.InvariantCulture).ToString("x2", CultureInfo.InvariantCulture)));
    }

    private static JsonObject ListingInspectNode(ListingContainer container)
    {
        var state = new JsonObject
        {
            ["Status"] = container.Running ? "running" : "exited", ["Running"] = container.Running, ["ExitCode"] = 0,
            ["StartedAt"] = ListingTime(container.StartedHoursAgo),
            ["FinishedAt"] = container.Running ? "" : ListingTime(3)
        };
        var config = new JsonObject
        {
            ["Image"] = container.Image, ["User"] = "", ["WorkingDir"] = "", ["Env"] = new JsonArray(),
            ["Labels"] = new JsonObject()
        };
        if (container.HasHealthCheck)
        {
            config["Healthcheck"] = new JsonObject
            {
                ["Test"] = new JsonArray((JsonNode)"CMD-SHELL", (JsonNode)"exit 0"),
                ["Interval"] = 30000000000, ["Timeout"] = 5000000000, ["StartPeriod"] = 0, ["Retries"] = 3
            };
            state["Health"] = new JsonObject
            {
                ["Status"] = "healthy", ["FailingStreak"] = 0, ["Log"] = new JsonArray()
            };
        }
        var ports = new JsonObject();
        foreach (var port in container.Ports)
            ports[port.Key] = port.HostPort.Length == 0
                ? new JsonArray()
                : new JsonArray(new JsonObject { ["HostIp"] = port.HostIp, ["HostPort"] = port.HostPort });
        var networks = new JsonObject();
        if (container.Running)
            foreach (var name in container.Networks)
            {
                var network = listingNetworks.Single(candidate => candidate.Name == name);
                var address = ListingAddress(network, container.Name);
                networks[name] = new JsonObject
                {
                    ["IPAddress"] = address, ["Gateway"] = network.Gateway, ["MacAddress"] = ListingMac(address),
                    ["IPPrefixLen"] = 16, ["Aliases"] = new JsonArray(), ["Links"] = new JsonArray(),
                    ["DriverOpts"] = new JsonObject()
                };
            }
        return new JsonObject
        {
            ["Id"] = container.Id, ["Name"] = "/" + container.Name, ["Created"] = ListingTime(container.StartedHoursAgo + 1),
            ["Image"] = ListingImageId(container.Image),
            ["State"] = state,
            ["HostConfig"] = new JsonObject
            {
                ["NetworkMode"] = container.Networks[0], ["Memory"] = 0, ["NanoCpus"] = 0, ["Ulimits"] = new JsonArray(),
                ["RestartPolicy"] = new JsonObject { ["Name"] = "no", ["MaximumRetryCount"] = 0 },
                ["CapAdd"] = new JsonArray(), ["CapDrop"] = new JsonArray()
            },
            ["Config"] = config,
            ["Ports"] = ports,
            ["Mounts"] = new JsonArray(container.Mounts.Select(mount => (JsonNode)new JsonObject
            {
                ["Type"] = "volume", ["Name"] = mount.Volume, ["Source"] = "/var/lib/wslc/volumes/" + mount.Volume,
                ["Destination"] = mount.Target, ["ReadWrite"] = true
            }).ToArray()),
            ["Labels"] = new JsonObject(),
            ["NetworkSettings"] = new JsonObject { ["Networks"] = networks }
        };
    }

    private static string ListingNetworkInspect(string[] ids)
    {
        var array = new JsonArray();
        foreach (var id in ids)
        {
            var network = ListingFindNetwork(id)!;
            var endpoints = new JsonObject();
            foreach (var member in network.Members)
            {
                var address = ListingAddress(network, member);
                endpoints[ListingContainerId(member)] = new JsonObject
                {
                    ["Name"] = member, ["EndpointID"] = ListingHash("endpoint", network.Name + "/" + member),
                    ["MacAddress"] = ListingMac(address), ["IPv4Address"] = address + "/16", ["IPv6Address"] = ""
                };
            }
            array.Add(new JsonObject
            {
                ["Id"] = network.Id, ["Name"] = network.Name, ["Created"] = "2026-12-20T09:14:31Z",
                ["Driver"] = "bridge", ["Scope"] = "local", ["EnableIPv4"] = true, ["EnableIPv6"] = false,
                ["Internal"] = network.Internal, ["Attachable"] = false, ["Ingress"] = false, ["ConfigOnly"] = false,
                ["ConfigFrom"] = new JsonObject { ["Network"] = "" },
                ["IPAM"] = new JsonObject
                {
                    ["Driver"] = "default",
                    ["Config"] = new JsonArray(new JsonObject
                    {
                        ["Subnet"] = network.Subnet, ["Gateway"] = network.Gateway
                    }),
                    ["Options"] = new JsonObject()
                },
                ["Options"] = new JsonObject(), ["Labels"] = new JsonObject(), ["Containers"] = endpoints,
                ["Status"] = new JsonObject()
            });
        }
        return array.ToJsonString();
    }

    // The usage of the four containers that run. CPU and memory move in slow waves, and the worker works in bursts, so
    // that a live run draws charts that look like a PC at work. A reading is a number, so the same reading gives the same values.
    private static readonly (string Name, double CpuBase, double CpuWave, double CpuRate, double MemoryMiB,
        double MemoryWave, ulong Processes)[] listingUsage =
    [
        ("nginx-web", 0.4, 1.8, 0.45, 9.6, 0.4, 3),
        ("postgres-db", 1.2, 5.5, 0.30, 71.0, 2.5, 9),
        ("redis-cache", 0.5, 1.4, 0.62, 12.4, 0.6, 4),
        ("task-worker", 9.0, 36.0, 0.85, 78.0, 7.5, 5)
    ];

    private const double listingMemoryLimitMiB = 1996.8;

    internal static IReadOnlyList<ContainerStatsSample> ListingUsageRows(int reading) =>
    [
        .. listingUsage.Select(usage =>
        {
            var wave = (Math.Sin(reading * usage.CpuRate) + 1) / 2;
            var cpu = usage.CpuBase + usage.CpuWave * wave * wave;
            var memory = usage.MemoryMiB + usage.MemoryWave * Math.Sin(reading * 0.31 + usage.CpuRate);
            return new ContainerStatsSample
            {
                ID = ListingContainerId(usage.Name), Name = usage.Name,
                CPUPerc = cpu.ToString("0.00", CultureInfo.InvariantCulture) + "%",
                MemUsage = memory.ToString("0.0", CultureInfo.InvariantCulture) + "MiB / 1.95GiB",
                MemPerc = (memory / listingMemoryLimitMiB * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%",
                NetIO = (reading * 1.3 + 12).ToString("0.0", CultureInfo.InvariantCulture) + "kB / " +
                    (reading * 0.8 + 4).ToString("0.0", CultureInfo.InvariantCulture) + "kB",
                BlockIO = "0B / 0B", PIDs = usage.Processes
            };
        })
    ];

    // Some harmless lines of a web server: requests, and a notice that its workers started. Every line has the time that
    // WSLc prints with --timestamps, counted back from now.
    private sealed class ListingLogSource : IContainerLogSource
    {
        public async IAsyncEnumerable<LogChunk> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            var lines = ListingLogLines();
            for (var index = 0; index < lines.Length; index++)
            {
                var when = now.AddSeconds(-7 * (lines.Length - index));
                var stamp = when.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'00Z'", CultureInfo.InvariantCulture);
                yield return new(LogOutput.StandardOutput, Encoding.UTF8.GetBytes(stamp + " " + lines[index] + Environment.NewLine));
            }
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    internal static string[] ListingLogLines() =>
    [
        "/docker-entrypoint.sh: Configuration complete; ready for start up",
        "nginx: [notice] 1#1: nginx/1.27.3",
        "nginx: [notice] 1#1: start worker processes",
        "172.20.0.1 - - \"GET / HTTP/1.1\" 200 615 \"-\" \"Mozilla/5.0\"",
        "172.20.0.1 - - \"GET /styles.css HTTP/1.1\" 200 1284 \"-\" \"Mozilla/5.0\"",
        "172.20.0.1 - - \"GET /app.js HTTP/1.1\" 200 9482 \"-\" \"Mozilla/5.0\"",
        "172.20.0.1 - - \"GET /favicon.ico HTTP/1.1\" 200 318 \"-\" \"Mozilla/5.0\"",
        "172.20.0.4 - - \"GET /health HTTP/1.1\" 200 2 \"-\" \"healthcheck\"",
        "172.20.0.1 - - \"GET /about HTTP/1.1\" 200 2210 \"-\" \"Mozilla/5.0\"",
        "172.20.0.4 - - \"GET /health HTTP/1.1\" 200 2 \"-\" \"healthcheck\"",
        "172.20.0.1 - - \"GET /contact HTTP/1.1\" 200 1873 \"-\" \"Mozilla/5.0\""
    ];

    // Three agent sandboxes of one launch: two that run and one that stopped. A sandbox has no policy on the card, as one that
    // an earlier launch made would not, so the cards say nothing about a list of allowed hosts: the shipped build has no
    // approved destinations. The two that run have different times left, and each has the output that it used so far. The
    // client configuration is the one that the Store build writes: its alias and its package, for a profile that nobody has.
    private const string listingAgentCommand =
        @"C:\Users\User\AppData\Local\Microsoft\WindowsApps\MightyB.PodWin_d0y5j9g26c5nc\podwin-mcp.exe";

    private const string listingAgentExecutable =
        @"C:\Program Files\WindowsApps\MightyB.PodWin_2.0.1.0_x64__d0y5j9g26c5nc\PodWin.exe";

    private static NativeSmokeAgentSandboxSnapshot ListingSandboxSnapshot(DateTimeOffset now, RuntimeChannel channel)
    {
        var builder = Guid.Parse("7c1e4a92-5d38-4b1f-9a60-2e8f3b7d41c5");
        var reviewer = Guid.Parse("e0b35d18-7a42-4c96-8f13-b5d9a6c20e74");
        var tests = Guid.Parse("a94f2c6d-1b87-4e05-b3d2-6c58f09e1a37");
        return ServingSnapshot(channel) with
        {
            Status = "Listener serving for this launch.",
            ClientConfiguration = McpClientConfigurations.Build(McpClientFormat.Json, listingAgentCommand,
                ["--pipe", "podwin-mcp-5c3e8a1f", "--app-executable", listingAgentExecutable]),
            Sandboxes =
            [
                new(builder, ListingContainerId("sandbox-builder"), SandboxState.Running,
                    now.AddMinutes(-10), now.AddMinutes(50), 18420),
                new(reviewer, ListingContainerId("sandbox-reviewer"), SandboxState.Running,
                    now.AddMinutes(-22), now.AddMinutes(98), 6875),
                new(tests, ListingContainerId("sandbox-tests"), SandboxState.Stopped,
                    now.AddMinutes(-47), now.AddMinutes(13), 41230)
            ],
            OutputBytesUsed = ImmutableDictionary<Guid, long>.Empty
                .Add(builder, 786432)
                .Add(reviewer, 131072)
                .Add(tests, 2621440)
        };
    }
}
