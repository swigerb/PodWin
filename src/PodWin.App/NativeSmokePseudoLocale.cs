using Microsoft.Windows.Globalization;

namespace PodWin.App;

// Excluded from every configuration except NativeSmoke; the argument only selects the generated qps-ploc resources.
internal static class NativeSmokePseudoLocale
{
    internal static void ApplyFromArguments(IReadOnlyCollection<string> arguments)
    {
        if (arguments.Contains(NativeSmokeRuntime.PseudoLocaleArgument, StringComparer.Ordinal))
            ApplicationLanguages.PrimaryLanguageOverride = NativeSmokeRuntime.PseudoLocaleTag;
    }
}
