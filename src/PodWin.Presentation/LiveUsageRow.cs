using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PodWin.Presentation;

/// <summary>
/// One running container in live usage. The row is kept and updated in place on every reading, so a list that has
/// keyboard focus is not rebuilt every few seconds. Its accessible name has no values in it: a name that changed
/// with every reading would be announced again and again. The values are in text that is not a live region.
/// </summary>
public sealed partial class LiveUsageRow : ObservableObject
{
    private readonly IUiStrings strings;

    public LiveUsageRow(string id, string name, IUiStrings strings)
    {
        Id = id;
        Name = name;
        this.strings = strings;
        ShortId = ContainersViewModel.ShortId(id);
        AccessibleName = string.Format(CultureInfo.CurrentCulture, strings.GetString("ResourceUsageLiveRowName"), name, id);
        CpuChartText = UsageChartText.Cpu(strings, UsageSeries.Empty);
        MemoryChartText = UsageChartText.Memory(strings, UsageSeries.Empty);
    }

    public string Id { get; }
    public string Name { get; }
    public string ShortId { get; }
    public string AccessibleName { get; }

    [ObservableProperty] private string cpu = "";
    [ObservableProperty] private string memory = "";
    [ObservableProperty] private UsageSeries cpuSeries = UsageSeries.Empty;
    [ObservableProperty] private UsageSeries memorySeries = UsageSeries.Empty;
    [ObservableProperty] private string cpuChartText = "";
    [ObservableProperty] private string memoryChartText = "";

    /// <summary>Adds one reading. A value that was not reported is a gap in its chart, never zero.</summary>
    internal void AddReading(string cpuText, string memoryText, double? cpuValue, double? memoryValue)
    {
        Cpu = cpuText;
        Memory = memoryText;
        CpuSeries = CpuSeries.Add(cpuValue);
        MemorySeries = MemorySeries.Add(memoryValue);
        CpuChartText = UsageChartText.Cpu(strings, CpuSeries);
        MemoryChartText = UsageChartText.Memory(strings, MemorySeries);
    }
}
