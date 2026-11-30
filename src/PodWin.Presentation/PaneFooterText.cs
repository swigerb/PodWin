using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public static class PaneFooterText
{
    public static string Compose(string? runtimeVersion, RuntimeChannel channel, IUiStrings strings)
    {
        var channelText = strings.GetString(channel switch
        {
            RuntimeChannel.Direct => "ShellPaneFooterChannelDirect",
            RuntimeChannel.Store => "ShellPaneFooterChannelStore",
            _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, null)
        });
        return string.IsNullOrWhiteSpace(runtimeVersion)
            ? channelText
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ShellRuntimeVersion"), runtimeVersion) +
                strings.GetString("ShellStatusSeparator") + channelText;
    }
}
