using System.Globalization;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;
using Serilog.Formatting.Json;

namespace PodWin.Presentation.Logging;

/// <summary>
/// The local log: one JSON line for each event in a file for each day, and the newest events in memory. It has no network
/// sink. Every event goes through <see cref="SafeLogFilter"/> first.
/// </summary>
public sealed class PodWinLog : IDisposable
{
    public const long MaxFileBytes = 2 * 1024 * 1024;
    public const int MaxFiles = 20;
    public static readonly TimeSpan Retention = TimeSpan.FromDays(14);

    private readonly Logger pipeline;
    private readonly Logger sinks;
    private readonly SerilogLoggerFactory factory;

    private PodWinLog(Logger sinks, RecentLogEvents recent, PodWinLogHost host)
    {
        this.sinks = sinks;
        Recent = recent;
        pipeline = new LoggerConfiguration()
            .MinimumLevel.Warning()
            .MinimumLevel.Override("PodWin", LogEventLevel.Debug)
            .WriteTo.Sink(new SafeLogFilter(sinks, host))
            .CreateLogger();
        factory = new SerilogLoggerFactory(pipeline);
        Operations = new OperationLog(factory.CreateLogger<OperationLog>());
    }

    public RecentLogEvents Recent { get; }
    public OperationLog Operations { get; }

    /// <summary>Sends every <c>ILogger</c> of the app through this log. The log outlives the services, so they never close it.</summary>
    public void AddTo(ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);
        logging.SetMinimumLevel(LogLevel.Debug).AddSerilog(pipeline, dispose: false);
    }

    /// <param name="directory">The diagnostics folder, or nothing to keep the events in memory only.</param>
    /// <param name="host">The facts that every event carries.</param>
    /// <param name="recentCapacity">How many events the memory holds.</param>
    public static PodWinLog Create(string? directory, PodWinLogHost host, int recentCapacity = RecentLogEvents.DefaultCapacity)
    {
        ArgumentNullException.ThrowIfNull(host);
        var recent = new RecentLogEvents(recentCapacity);
        var configuration = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(recent);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            // Serilog keeps a failure to write to itself, so a full disk or a locked file never stops PodWin.
            configuration.WriteTo.File(
                new JsonFormatter(renderMessage: true, formatProvider: CultureInfo.InvariantCulture),
                Path.Combine(directory, "podwin-.log"),
                rollingInterval: RollingInterval.Day,
                rollOnFileSizeLimit: true,
                fileSizeLimitBytes: MaxFileBytes,
                retainedFileCountLimit: MaxFiles,
                retainedFileTimeLimit: Retention,
                // A second PodWin process writes a few lines before it hands over to the first one.
                shared: true);
        }

        return new PodWinLog(configuration.CreateLogger(), recent, host);
    }

    // Main returns before the cleanup thread is done, and a crash ends the process from any thread, so the log of the app closes
    // with the process and not with a scope.
    public void CloseWithProcess() => AppDomain.CurrentDomain.ProcessExit += (_, _) =>
    {
        Operations.Stopping(Environment.ExitCode);
        Dispose();
    };

    public void Dispose()
    {
        factory.Dispose();
        pipeline.Dispose();
        sinks.Dispose();
    }
}
