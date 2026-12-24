namespace PodWin.Core;

/// <summary>Reports on the calling thread, so that the order of the reports is the order of the calls.</summary>
internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
