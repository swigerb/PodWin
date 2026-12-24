using Microsoft.Extensions.DependencyInjection;
using PodWin.Core;
using PodWin.Core.Policy;
using PodWin.Presentation;

namespace PodWin.App;

// The WSL policy of the NativeSmoke build. The registry key is a fake, so no smoke run reads the real registry, and WSLc
// answers from memory, so no run touches WSLc. Without an argument no key exists and no policy is set: the Environment
// page then has no "Managed by your organization" section. The picker scenario shares its key with the Environment
// page, so the page and the Pull image dialog never disagree about the organization.
internal static class NativeSmokePolicy
{
    // Selects the -ManagedPolicy scenario: containers are blocked, the privileged policy has the wrong type, and 200
    // registries are allowed. The first discovery works, as it did before the policy took effect, and every later call is
    // refused the way WSLc refuses once the organization has turned containers off.
    internal const string ManagedArgument = "--native-smoke-managed-policy";

    internal static NativeSmokePolicyClipboard Clipboard { get; } = new();

    internal static IWslPolicyRegistry CreateRegistry(IReadOnlyCollection<string>? arguments = null)
    {
        var all = arguments ?? Environment.GetCommandLineArgs();
        return all.Contains(ManagedArgument, StringComparer.Ordinal)
            ? new NativeSmokeManagedPolicyRegistry()
            : new NativeSmokePolicyRegistry(all.Contains(NativeSmokeImagePicker.ScenarioArgument, StringComparer.Ordinal));
    }

    // The runner of discovery and of every other WSLc call. Only the -ManagedPolicy scenario changes it.
    internal static ICommandRunner WrapRunner(ICommandRunner runner, IReadOnlyCollection<string>? arguments = null) =>
        (arguments ?? Environment.GetCommandLineArgs()).Contains(ManagedArgument, StringComparer.Ordinal)
            ? new NativeSmokeContainersRefusingRunner(runner)
            : runner;

    internal static void Register(IServiceCollection services, IReadOnlyCollection<string>? arguments = null) =>
        services.AddSingleton<IWslPolicyRegistry>(_ => CreateRegistry(arguments));
}

// The policy key of the -ManagedPolicy scenario: WSL containers are turned off, the value of the privileged policy is
// text and not a DWORD, and 200 registries are allowed. The first of them is 253 characters long, the longest name that
// DNS allows, so the list has a name that wraps at every width.
internal sealed class NativeSmokeManagedPolicyRegistry : IWslPolicyRegistry
{
    internal const int RegistryCount = 200;

    // Four labels of 63, 63, 63 and 61 characters, with three dots between them.
    internal static string LongestRegistry { get; } =
        string.Join('.', new string('a', 63), new string('b', 63), new string('c', 63), new string('d', 61));

    // The reader sorts the values of the list by name, so the names are padded to keep this order.
    internal static IReadOnlyList<string> Registries { get; } =
    [
        LongestRegistry,
        .. Enumerable.Range(2, RegistryCount - 1).Select(number => $"registry-{number:D3}.contoso.invalid")
    ];

    internal static string ListText { get; } = string.Join(Environment.NewLine, Registries);

    public IReadOnlyList<PolicyRegistryValue>? ReadKey(string subKey) => subKey switch
    {
        "" =>
        [
            new(WslPolicyReader.ContainersName, PolicyValueKind.DWord, 0),
            new(WslPolicyReader.PrivilegedContainersName, PolicyValueKind.Text, Text: "yes")
        ],
        WslPolicyReader.RegistryAllowlistKeyName =>
        [
            .. Registries.Select((registry, index) =>
                new PolicyRegistryValue($"AllowedRegistry{index + 1:D3}", PolicyValueKind.Text, Text: registry))
        ],
        _ => null
    };
}

// WSLc's answer in the -ManagedPolicy scenario. The first discovery gets through, and every call after it is refused with
// the code name that the CLI prints, the way WSLc refuses a person once the organization has turned containers off. WSLc
// refuses every call and not only discovery, so a step of a journey that asks anything else can't pass by luck.
internal sealed class NativeSmokeContainersRefusingRunner(ICommandRunner inner) : ICommandRunner
{
    private static readonly string[] discovery = ["info", "--format", "json"];
    private int discovered;

    public async Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref discovered) == 1)
            return new CommandResult(1, "", "Error code: WSLC_E_CONTAINER_DISABLED");
        var result = await inner.RunAsync(arguments, cancellationToken);
        if (arguments.SequenceEqual(discovery))
            Volatile.Write(ref discovered, 1);
        return result;
    }
}

// The clipboard of the Copy list button. It takes only the lists of the two scenarios, so a run never writes anything else
// to the clipboard, and it keeps what it was given for a journey to compare.
internal sealed class NativeSmokePolicyClipboard : IClipboardTextWriter
{
    private static readonly string pickerListText = string.Join(Environment.NewLine, "mcr.microsoft.com", "docker.io");

    internal string Text { get; private set; } = "";
    internal int Writes { get; private set; }

    public bool TrySetText(string text, ClipboardWriteOptions options)
    {
        if (options != ClipboardWriteOptions.Private ||
            text != NativeSmokeManagedPolicyRegistry.ListText && text != pickerListText)
            return false;
        Text = text;
        Writes++;
        return true;
    }
}
