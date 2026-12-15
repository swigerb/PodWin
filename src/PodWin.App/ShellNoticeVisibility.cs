using Microsoft.UI.Xaml;

namespace PodWin.App;

public static class ShellNoticeVisibility
{
    public static Visibility For(bool hasSettingsNotice, bool hasActionNotice, bool hasRuntimeVersionNotice) =>
        hasSettingsNotice || hasActionNotice || hasRuntimeVersionNotice ? Visibility.Visible : Visibility.Collapsed;
}
