using System.Text.Json.Serialization;

namespace PodWin.Presentation;

public sealed record MonitorWorkArea([property: JsonRequired] string Id,
    [property: JsonRequired] double X, [property: JsonRequired] double Y,
    [property: JsonRequired] double Width, [property: JsonRequired] double Height,
    [property: JsonRequired] double DpiScale, bool IsPrimary = false)
{
    internal bool IsValid => !string.IsNullOrWhiteSpace(Id) &&
        WindowPlacement.Coordinate(X) && WindowPlacement.Coordinate(Y) &&
        WindowPlacement.Length(Width) && WindowPlacement.Length(Height) &&
        double.IsFinite(DpiScale) && DpiScale is >= 0.5 and <= 8;
}

/// <summary>Version 1 stores physical pixels and the source monitor's work area and DPI.</summary>
public sealed record WindowPlacement([property: JsonRequired] int Version,
    [property: JsonRequired] double X, [property: JsonRequired] double Y,
    [property: JsonRequired] double Width, [property: JsonRequired] double Height,
    [property: JsonRequired] bool IsMaximized, [property: JsonRequired] MonitorWorkArea Monitor)
{
    [JsonIgnore]
    public bool IsValid => Version == 1 && Monitor is { IsValid: true } &&
        Coordinate(X) && Coordinate(Y) && Length(Width) && Length(Height);

    // Bound arithmetic well below the native signed 32-bit coordinate limit.
    internal static bool Coordinate(double value) => double.IsFinite(value) && Math.Abs(value) <= 10_000_000;
    internal static bool Length(double value) => Coordinate(value) && value > 0;
}

public sealed record ResolvedWindowPlacement(double X, double Y, double Width, double Height,
    bool IsMaximized, string? MonitorId);

public static class WindowPlacementResolver
{
    public static ResolvedWindowPlacement Default { get; } = new(0, 0, 1200, 800, false, null);

    /// <summary>
    /// Keeps the entire restore rectangle within one work area, including its title bar.
    /// If the work area is smaller than the effective minimum, reachability takes precedence.
    /// No usable monitors returns the 96-DPI physical-pixel startup fallback.
    /// </summary>
    public static ResolvedWindowPlacement Resolve(WindowPlacement? saved,
        IReadOnlyList<MonitorWorkArea> monitors, double minimumEffectiveWidth, double minimumEffectiveHeight)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        var usable = monitors.Where(m => m is { IsValid: true }).ToArray();
        if (usable.Length == 0)
            return Default;
        if (!WindowPlacement.Length(minimumEffectiveWidth) || !WindowPlacement.Length(minimumEffectiveHeight))
            throw new ArgumentOutOfRangeException(nameof(minimumEffectiveWidth));
        if (saved is not { IsValid: true })
            saved = null;
        var target = usable.FirstOrDefault(m => m.Id == saved?.Monitor.Id) ??
            usable.FirstOrDefault(m => m.IsPrimary) ?? usable[0];
        var ratio = target.DpiScale / (saved?.Monitor.DpiScale ?? target.DpiScale);
        var defaultScale = saved is null ? target.DpiScale : ratio;
        var width = Math.Min(target.Width, Math.Max(Math.Ceiling(minimumEffectiveWidth * target.DpiScale),
            Math.Ceiling((saved?.Width ?? Default.Width) * defaultScale)));
        var height = Math.Min(target.Height, Math.Max(Math.Ceiling(minimumEffectiveHeight * target.DpiScale),
            Math.Ceiling((saved?.Height ?? Default.Height) * defaultScale)));
        var x = saved is null ? target.X + (target.Width - width) / 2 :
            target.X + (saved.X - saved.Monitor.X) * ratio;
        var y = saved is null ? target.Y + (target.Height - height) / 2 :
            target.Y + (saved.Y - saved.Monitor.Y) * ratio;
        return new(Math.Clamp(x, target.X, target.X + target.Width - width),
            Math.Clamp(y, target.Y, target.Y + target.Height - height),
            width, height, saved?.IsMaximized ?? false, target.Id);
    }
}
