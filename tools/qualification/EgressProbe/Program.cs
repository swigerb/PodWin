using System.Runtime.InteropServices;
using PodWin.Qualification.EgressProbe;

ProbeVmIdentity identity;
try
{
    identity = await HostProbe.ReadVmIdentityAsync(CancellationToken.None).ConfigureAwait(false);
}
catch
{
    identity = new(null, null, null, null, null);
}
if (!ProbeGuard.Allows(
        args,
        Environment.GetEnvironmentVariable("PODWIN_Q550_DISPOSABLE_VM"),
        Environment.OSVersion.Version.Build,
        RuntimeInformation.OSArchitecture,
        identity))
{
    Console.WriteLine(ProbeGuard.Refusal);
    return 2;
}

try
{
    var parsed = Parse(args);
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
    };

    if (parsed.Cleanup)
    {
        bool cleaned = await ProbeSession.CleanupActiveAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        Console.WriteLine(cleaned
            ? "EgressProbe cleanup: recorded disposable session terminated."
            : "EgressProbe cleanup: no recorded disposable session.");
        return 0;
    }
    if (string.Equals(parsed.Step, "crash-host", StringComparison.Ordinal))
    {
        await ProbeSteps.CrashHostAsync(cts.Token).ConfigureAwait(false);
        return 1;
    }
    if (string.IsNullOrWhiteSpace(parsed.Step))
    {
        PrintUsage();
        return 64;
    }

    ProbeStepOutcome outcome = await ProbeSteps.RunAsync(parsed.Step, parsed.Image, cts.Token)
        .ConfigureAwait(false);
    return outcome.ExitCode;
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(EvidenceSanitizer.SanitizeCurrent(ex.Message));
    PrintUsage();
    return 64;
}
catch (Exception ex)
{
    Exception root = ProbeOperationException.Root(ex);
    string operation = ProbeOperationException.Find(ex)?.Operation ?? "probe";
    Console.Error.WriteLine(
        $"EgressProbe failed: {operation}; " +
        $"{EvidenceSanitizer.SanitizeCurrent(root.GetType().Name)} (0x{root.HResult:X8}).");
    return 1;
}

static ParsedArguments Parse(string[] arguments)
{
    string? step = null;
    string? image = null;
    bool cleanup = false;
    for (int index = 0; index < arguments.Length; index++)
    {
        string argument = arguments[index];
        if (argument == "--confirm-disposable-vm")
            continue;
        if (argument == "--cleanup")
        {
            cleanup = true;
            continue;
        }
        if (argument == "--image")
        {
            if (++index >= arguments.Length || arguments[index].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("--image requires an image reference.");
            image = arguments[index];
            continue;
        }
        if (step is null)
            step = argument;
        else
            throw new ArgumentException($"Unexpected argument '{argument}'.");
    }
    if (cleanup && step is not null)
        throw new ArgumentException("--cleanup cannot be combined with a probe step.");
    return new(step, image, cleanup);
}

static void PrintUsage() =>
    Console.Error.WriteLine(
        "Usage: EgressProbe P0..P10 [--image <ref>] --confirm-disposable-vm; " +
        "EgressProbe P5-recovery --confirm-disposable-vm; " +
        "EgressProbe --cleanup --confirm-disposable-vm; " +
        "EgressProbe crash-host --confirm-disposable-vm");

internal sealed record ParsedArguments(string? Step, string? Image, bool Cleanup);
