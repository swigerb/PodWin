using Microsoft.UI.Xaml;

namespace PodWin.App;

public static class ShellNoticeVisibility
{
    public static Visibility For(bool hasSettingsNotice, bool hasActionNotice) =>
        hasSettingsNotice || hasActionNotice ? Visibility.Visible : Visibility.Collapsed;
}
