using System.Text.Json.Nodes;
using PodWin.Core;

namespace PodWin.Core.Tests;

internal static class BatchInspectFakes
{
    private static readonly Lazy<JsonNode> container = new(() => Template("container-inspect"));
    private static readonly Lazy<JsonNode> network = new(() => Template("network-inspect"));

    private static JsonNode Template(string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json")))!.AsArray()[0]!;

    public static string ContainerInspectArray(params string[] ids)
    {
        JsonArray array = [];
        foreach (var id in ids)
        {
            var node = container.Value.DeepClone();
            node["Id"] = id;
            // The fixture mounts a volume that volume inventory fakes do not list.
            node["Mounts"] = new JsonArray();
            array.Add(node);
        }
        return array.ToJsonString();
    }

    public static string NetworkInspectArray(params (string Id, string Name)[] networks)
    {
        JsonArray array = [];
        foreach (var (id, name) in networks)
        {
            var node = network.Value.DeepClone();
            node["Id"] = id;
            node["Name"] = name;
            array.Add(node);
        }
        return array.ToJsonString();
    }

    internal sealed class InspectRunner : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];
        public Func<string[], CommandResult?>? Override { get; init; }

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var argv = arguments.ToArray();
            Calls.Add(argv);
            return Task.FromResult(Override?.Invoke(argv) ?? Generate(argv));
        }

        public static CommandResult Generate(string[] argv) => argv[2] switch
        {
            "container" => new(0, ContainerInspectArray(argv[6..]), ""),
            _ => new(0, NetworkInspectArray(argv[6..].Select(id => (id, "n-" + id)).ToArray()), "")
        };
    }
}
