using System.Reflection;
using System.Text;

namespace PodWin.Core.Egress;

internal static class RelayScripts
{
    internal const string PythonResourceName = "PodWin.Core.Egress.Relay.relay.py";
    internal const string PerlResourceName = "PodWin.Core.Egress.Relay.relay.pl";

    private static readonly Lazy<string> python = new(
        () => Load(PythonResourceName), isThreadSafe: true);
    private static readonly Lazy<string> perl = new(
        () => Load(PerlResourceName), isThreadSafe: true);

    internal static string Python => python.Value;
    internal static string Perl => perl.Value;

    internal static string[] Argv(byte variant, ushort port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1024);
        string value = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return variant switch
        {
            1 => ["python3", "-I", "-S", "-u", "-c", Python, "pwrp1", value],
            2 => ["perl", "-e", Perl, "--", "pwrp1", value],
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
    }

    private static string Load(string resourceName)
    {
        Assembly assembly = typeof(RelayScripts).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"Missing embedded relay resource '{resourceName}'.");
        using var reader = new StreamReader(
            stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
