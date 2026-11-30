using PodWin.Core;
using System.Security.Cryptography;
using System.Text;
using YamlDotNet.RepresentationModel;

namespace PodWin.Compose;

/// <summary>
/// Plans explicitly named, image-based services with network_mode: none and simple resources.
/// Implicit Compose networks remain blocking, not runtime-default substitutes.
/// </summary>
public static class ComposePlanner
{
    public static ComposePlan BuildPreview(ComposeDocument document, RuntimeSession session,
        RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(capabilities);
        List<ComposePlanDiagnostic> diagnostics = [];
        HashSet<ComposePlanDiagnostic> seenDiagnostics = [];
        if (!document.IsProjectResolved)
            Add(ComposePlanCode.ProjectNotResolved);
        if (document.Services.Count == 0)
            Add(ComposePlanCode.EmptyProject);
        if (!RuntimeCapabilities.IsReviewedClientVersion(capabilities.ClientVersion) ||
            !RuntimeCapabilities.Evaluate(capabilities, RuntimeOperation.ContainerCreateStartStopDelete).IsAvailable)
            Add(ComposePlanCode.UnavailableCapability);
        if (document.IsProjectResolved && document.ProjectScope is null)
            Add(ComposePlanCode.ProjectNotResolved);
        if (document.UnknownKeys.Keys.Any(key => key is not ("networks" or "volumes") && !IsExtension(key)))
            Add(ComposePlanCode.UnsupportedRootKey);

        List<ComposePlanResourceStep> resourceSteps = [];
        AddResourceSteps("networks", ComposePlanResourceKind.Network, "bridge", "bridge",
            ComposePlanCode.UnsupportedNetworkResource, ComposePlanCode.UnsupportedNetworkExternal,
            ComposePlanCode.UnsupportedNetworkDriverOptions);
        // Pinned to microsoft/WSL 42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0:
        // WSLc's guest driver backs Docker's local driver; "local" is not a create driver.
        AddResourceSteps("volumes", ComposePlanResourceKind.Volume, "local", "guest",
            ComposePlanCode.UnsupportedVolumeResource, ComposePlanCode.UnsupportedVolumeExternal,
            ComposePlanCode.UnsupportedVolumeDriverOptions);

        var names = document.Services.Keys.Order(StringComparer.Ordinal).ToArray();
        var indices = names.Select((name, index) => (name, index))
            .ToDictionary(item => item.name, item => item.index, StringComparer.Ordinal);
        var dependencies = new HashSet<int>[names.Length];
        var previews = new ContainerRunPreview?[names.Length];
        HashSet<string> containerNames = new(StringComparer.Ordinal);
        for (var index = 0; index < names.Length; index++)
        {
            var service = document.Services[names[index]];
            dependencies[index] = [];
            foreach (var key in service.UnknownKeys.Keys)
                if (!IsExtension(key) && key is not ("depends_on" or "network_mode" or "environment" or "env_file"))
                    Add(ComposePlanCode.UnsupportedServiceKey, index);
            if (!service.UnknownKeys.TryGetValue("network_mode", out var network) ||
                network is not YamlScalarNode { Value: "none" })
                Add(ComposePlanCode.UnsupportedNetworking, index);
            if (service.Hostname is not null || service.DomainName is not null ||
                service.RestartPolicy is not null || service.Entrypoint is not null)
                Add(ComposePlanCode.UnsupportedServiceField, index);
            // Empty Compose command clears image CMD; Core's empty argv inherits it.
            if (service.Command is { } command &&
                (command.StringValue is not null || command.Values is not { Count: > 0 }))
                Add(ComposePlanCode.UnsupportedCommand, index);
            if (service.ContainerName is null)
                Add(ComposePlanCode.MissingContainerName, index);
            else if (!containerNames.Add(service.ContainerName))
                Add(ComposePlanCode.DuplicateContainerName, index);
            if (service.ContainerEnvironment.Values.Any(entry => entry.Value is null))
                Add(ComposePlanCode.UnsetEnvironment, index);

            if (service.UnknownKeys.TryGetValue("depends_on", out var depends))
            {
                if (depends is YamlMappingNode)
                    Add(ComposePlanCode.UnsupportedDependencySemantics, index);
                else if (depends is not YamlSequenceNode sequence)
                    Add(ComposePlanCode.InvalidDependencies, index);
                else
                {
                    HashSet<string> seen = new(StringComparer.Ordinal);
                    foreach (var item in sequence)
                        if (item is not YamlScalarNode { Value: { Length: > 0 } dependency } || !seen.Add(dependency))
                            Add(ComposePlanCode.InvalidDependencies, index);
                        else if (!indices.TryGetValue(dependency, out var dependencyIndex))
                            Add(ComposePlanCode.MissingDependency, index);
                        else
                            dependencies[index].Add(dependencyIndex);
                }
            }

            previews[index] = ContainerRunCommandBuilder.BuildPreview(new()
            {
                Image = service.Image ?? "",
                Name = service.ContainerName,
                Detach = true,
                Command = service.Command?.Values ?? [],
                WorkingDirectory = service.WorkingDirectory,
                User = service.User,
                Networks = [new() { Name = "none" }],
                Environment = service.ContainerEnvironment.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                    .Where(entry => entry.Value.Value is not null)
                    .Select(entry => new ContainerEnvironmentVariable
                    {
                        Name = entry.Key, Value = entry.Value.Value!
                    }).ToArray()
            }, session, capabilities, ContainerCreationMode.Run);
            if (previews[index]!.Errors.Count != 0 &&
                !diagnostics.Any(diagnostic => diagnostic.Code == ComposePlanCode.UnavailableCapability))
                Add(ComposePlanCode.InvalidServiceConfiguration, index);
        }

        // Kahn's algorithm avoids recursion on deep untrusted dependency graphs.
        var dependents = Enumerable.Range(0, names.Length).Select(_ => new List<int>()).ToArray();
        var remaining = dependencies.Select(items => items.Count).ToArray();
        for (var index = 0; index < names.Length; index++)
            foreach (var dependency in dependencies[index])
                dependents[dependency].Add(index);
        SortedSet<int> ready = new(Enumerable.Range(0, names.Length).Where(index => remaining[index] == 0));
        List<int> order = [];
        while (ready.Count != 0)
        {
            var next = ready.Min;
            ready.Remove(next);
            order.Add(next);
            foreach (var dependent in dependents[next])
                if (--remaining[dependent] == 0)
                    ready.Add(dependent);
        }
        if (order.Count != names.Length)
            Add(ComposePlanCode.DependencyCycle);

        IEnumerable<int> serviceOrder = order.Count == names.Length ? order : Enumerable.Range(0, names.Length);
        var services = serviceOrder.Select(index => names[index]).ToArray();
        var steps = diagnostics.Count == 0
            ? order.Select(index => new ComposePlanStep(names[index], document.Services[names[index]].ContainerName!,
                previews[index]!.CliArguments!,
                Array.AsReadOnly(dependencies[index].Order().Select(dependency =>
                    new ComposePlanDependency(names[dependency], ComposeDependencyCondition.Started)).ToArray()))).ToArray()
            : [];
        var runnableResourceSteps = diagnostics.Count == 0 ? resourceSteps.ToArray() : [];
        return new(session, Array.AsReadOnly(services), Array.AsReadOnly(runnableResourceSteps),
            Array.AsReadOnly(steps), diagnostics.AsReadOnly());

        void Add(ComposePlanCode code, int? index = null)
        {
            var diagnostic = new ComposePlanDiagnostic(code, index);
            if (seenDiagnostics.Add(diagnostic))
                diagnostics.Add(diagnostic);
        }

        void AddResourceSteps(string rootKey, ComposePlanResourceKind kind, string defaultDriver, string createDriver,
            ComposePlanCode unsupportedCode, ComposePlanCode externalCode, ComposePlanCode driverOptionsCode)
        {
            if (!document.UnknownKeys.TryGetValue(rootKey, out var node))
                return;
            if (document.ProjectScope is null || node is not YamlMappingNode definitions)
            {
                Add(unsupportedCode);
                return;
            }

            var resources = new List<(string Key, YamlNode Definition)>();
            foreach (var (keyNode, definition) in definitions.Children)
            {
                if (keyNode is not YamlScalarNode { Value: { } key } || !IsResourceKey(key))
                    Add(unsupportedCode);
                else
                    resources.Add((key, definition));
            }

            foreach (var (key, definition) in resources.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                if (definition is not YamlMappingNode options)
                {
                    Add(unsupportedCode);
                    continue;
                }

                var supported = true;
                foreach (var (optionNode, value) in options.Children)
                {
                    if (optionNode is not YamlScalarNode { Value: { } option })
                    {
                        Add(unsupportedCode);
                        supported = false;
                        continue;
                    }

                    if (option == "external")
                    {
                        Add(externalCode);
                        supported = false;
                    }
                    else if (option == "driver_opts")
                    {
                        Add(driverOptionsCode);
                        supported = false;
                    }
                    else if (option != "driver" ||
                        value is not YamlScalarNode { Value: { } driver } ||
                        !string.Equals(driver, defaultDriver, StringComparison.Ordinal))
                    {
                        Add(unsupportedCode);
                        supported = false;
                    }
                }

                if (!supported)
                    continue;
                var name = MakeResourceName(document.ProjectScope, key);
                string command = kind == ComposePlanResourceKind.Network ? "network" : "volume";
                List<string> arguments = ["--session", session.Name, command, "create", "--driver", createDriver, name];
                resourceSteps.Add(new(kind, name, Array.AsReadOnly(arguments.ToArray())));
            }
        }
    }

    private static string MakeResourceName(string projectScope, string key)
    {
        var identity = Encoding.UTF8.GetBytes(projectScope + "\0" + key);
        var hash = Convert.ToHexString(SHA256.HashData(identity)).ToLowerInvariant();
        return "podwin-compose-" + hash;
    }

    private static bool IsResourceKey(string key) =>
        key.Length > 0 && char.IsAsciiLetterOrDigit(key[0]) &&
        key.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '.' or '-');

    private static bool IsExtension(string key) => key.StartsWith("x-", StringComparison.Ordinal);
}
