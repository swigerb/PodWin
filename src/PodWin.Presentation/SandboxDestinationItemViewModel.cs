using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public sealed partial class SandboxDestinationItemViewModel(
    SandboxDestinationsViewModel parent, string entry) : ObservableObject
{
    public string Entry { get; } = entry;
    public string EntryName => SandboxDestinationText.Format(
        parent.Strings, "SandboxDestinationName", Entry);
    public string RemoveName => SandboxDestinationText.Format(
        parent.Strings, "SandboxDestinationRemoveName", Entry);
    public bool IsWildcard => NetworkPolicy.IsWildcard(Entry);
    private bool CanRemove() => !parent.IsBusy;
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync(CancellationToken token) => parent.RemoveAsync(Entry, token);
    internal void NotifyCanExecute() => RemoveCommand.NotifyCanExecuteChanged();
    public static string EntryAutomationId(string entry) => "SettingsSandboxDestination_" + Key(entry);
    public static string WildcardAutomationId(string entry) =>
        "SettingsSandboxDestinationWildcard_" + Key(entry);
    public static string RemoveAutomationId(string entry) =>
        "SettingsSandboxDestinationRemove_" + Key(entry);
    private static string Key(string entry) =>
        string.Join('_', (NetworkPolicy.IsWildcard(entry)
            ? "wildcard_" + entry[NetworkPolicy.WildcardPrefix.Length..] : entry).Split('.'));
}
