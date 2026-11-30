using System.Globalization;

namespace PodWin.Core;

public sealed record ContainerLogOptions(
    bool Follow = false, int Tail = 200, DateTimeOffset? Since = null, bool Timestamps = true);

public static class ContainerLogArguments
{
    public static IReadOnlyList<string> Build(RuntimeSession session, string container, ContainerLogOptions options)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(options);
        ValidateTarget(session.Name);
        ValidateTarget(container);
        ArgumentOutOfRangeException.ThrowIfNegative(session.Id);
        ArgumentOutOfRangeException.ThrowIfNegative(options.Tail);
        List<string> arguments = ["--session", session.Name, "container", "logs",
            "--tail", options.Tail.ToString(CultureInfo.InvariantCulture)];
        if (options.Follow) arguments.Add("--follow");
        if (options.Since is { } since)
        {
            arguments.Add("--since");
            arguments.Add(since.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture));
        }
        if (options.Timestamps) arguments.Add("--timestamps");
        arguments.Add(container);
        return arguments;
    }

    private static void ValidateTarget(string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        if (target.StartsWith('-') || target.Any(char.IsControl))
            throw new ArgumentException("Select a valid exact log target.", nameof(target));
    }
}
