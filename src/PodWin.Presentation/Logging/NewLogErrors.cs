using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog.Events;

namespace PodWin.Presentation.Logging;

/// <summary>How many errors came into the log since the person last looked, for the badge on the button of the log.</summary>
public sealed partial class NewLogErrors : ObservableObject, IDisposable
{
    private readonly RecentLogEvents? events;
    private readonly IUiStrings strings;
    private readonly Action<Action> post;

    /// <param name="post">Runs an action on the thread of the window.</param>
    public NewLogErrors(RecentLogEvents? events, IUiStrings strings, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(post);
        this.events = events;
        this.strings = strings;
        this.post = post;
        Count = events?.Snapshot().Count(IsError) ?? 0;
        if (events is not null)
            events.Added += Event_Added;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNew), nameof(AccessibleName))]
    public partial int Count { get; private set; }

    public bool HasNew => Count > 0;

    public string AccessibleName => Count switch
    {
        0 => strings.GetString("LogsButtonName"),
        1 => strings.GetString("LogsButtonOneNewName"),
        _ => string.Format(CultureInfo.CurrentCulture, strings.GetString("LogsButtonNewName"), Count)
    };

    /// <summary>The person has opened the log.</summary>
    public void Seen() => Count = 0;

    private static bool IsError(LogEvent logEvent) => logEvent.Level >= LogEventLevel.Error;

    private void Event_Added(LogEvent logEvent)
    {
        if (IsError(logEvent))
            post(() => Count++);
    }

    public void Dispose()
    {
        if (events is not null)
            events.Added -= Event_Added;
    }
}
