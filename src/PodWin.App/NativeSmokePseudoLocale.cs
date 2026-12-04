using System.Globalization;
using Microsoft.Windows.Globalization;

namespace PodWin.App;

// Excluded from every configuration except NativeSmoke; these arguments select test-only resource languages.
internal static class NativeSmokePseudoLocale
{
    internal static void ApplyFromArguments(IReadOnlyList<string> arguments)
    {
        var selected = NativeSmokeRuntime.ResolveLanguageOverride(arguments);
        if (selected is not null)
        {
            if (!string.Equals(selected, NativeSmokeRuntime.PseudoLocaleTag, StringComparison.OrdinalIgnoreCase))
                _ = CultureInfo.GetCultureInfo(selected);
            ApplicationLanguages.PrimaryLanguageOverride = selected;
        }
    }
}
