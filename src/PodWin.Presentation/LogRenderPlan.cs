namespace PodWin.Presentation;

/// <summary>
/// How the logs view turns its rendered paragraphs into the next presented lines: either reset
/// (clear, then append every next line) or remove <see cref="RemoveLeading"/> paragraphs from the
/// front and append next lines [<see cref="AppendFrom"/>, AppendFrom + AppendCount).
/// </summary>
public readonly record struct LogRenderPlan(bool Reset, int RemoveLeading, int AppendFrom, int AppendCount)
{
    public bool IsEmpty => !Reset && RemoveLeading == 0 && AppendCount == 0;

    public static LogRenderPlan Create(
        IReadOnlyList<PresentedLogLine> rendered, string renderedSearch,
        IReadOnlyList<PresentedLogLine> next, string nextSearch)
    {
        ArgumentNullException.ThrowIfNull(rendered);
        ArgumentNullException.ThrowIfNull(renderedSearch);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(nextSearch);
        if (!string.Equals(renderedSearch, nextSearch, StringComparison.Ordinal))
            return new(true, 0, 0, next.Count);
        if (next.Count == 0)
            return rendered.Count == 0 ? default : new(true, 0, 0, 0);
        int k = 0;
        while (k < rendered.Count && rendered[k].Line.Id < next[0].Line.Id)
            k++;
        int kept = rendered.Count - k;
        if (k == rendered.Count && k > 0)
            return new(true, 0, 0, next.Count);
        if (kept > next.Count)
            return new(true, 0, 0, next.Count);
        for (int i = 0; i < kept; i++)
            if (!ReferenceEquals(rendered[k + i], next[i]))
                return new(true, 0, 0, next.Count);
        return new(false, k, kept, next.Count - kept);
    }

    /// <summary>
    /// Applies this plan to <paramref name="rendered"/>: clears it on reset, otherwise removes the
    /// leading items, then appends <paramref name="create"/> of each planned next line. Arguments are
    /// validated before anything is changed.
    /// </summary>
    public void ApplyTo<T>(IList<T> rendered, IReadOnlyList<PresentedLogLine> next, Func<PresentedLogLine, T> create)
    {
        ArgumentNullException.ThrowIfNull(rendered);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentOutOfRangeException.ThrowIfNegative(RemoveLeading);
        ArgumentOutOfRangeException.ThrowIfNegative(AppendFrom);
        ArgumentOutOfRangeException.ThrowIfNegative(AppendCount);
        if (Reset ? RemoveLeading != 0 || AppendFrom != 0 : RemoveLeading > rendered.Count)
            throw new ArgumentException("The plan is inconsistent with the rendered list.", nameof(rendered));
        if (AppendFrom + AppendCount > next.Count)
            throw new ArgumentException("The plan appends beyond the next lines.", nameof(next));

        if (Reset)
            rendered.Clear();
        else
            for (int removed = 0; removed < RemoveLeading; removed++)
                rendered.RemoveAt(0);
        for (int index = AppendFrom; index < AppendFrom + AppendCount; index++)
            rendered.Add(create(next[index]));
    }
}
