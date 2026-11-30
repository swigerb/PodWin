namespace PodWin.Presentation;

public sealed class ComposeViewModel(IUiStrings strings) : UnavailablePageViewModel(
    strings, strings.GetString("ComposeUnavailableTitle"), strings.GetString("ComposeUnavailableMessage")) { }
