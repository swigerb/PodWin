#if PODWIN_QUAL_IMAGE305
namespace PodWin.Presentation;

internal static class Qualification92SessionAdmission
{
    internal const string Prefix = "podwin-qual92-";
    internal const string SingleInstanceKey = "PodWin.Qualification92";

    internal static string StorageRoot(string localAppData) =>
        Path.Combine(localAppData, "PodWin.Qual92");

    internal static bool IsAdmitted(PodWin.Core.RuntimeSession session) =>
        session.Name.Length > Prefix.Length &&
        session.Name.StartsWith(Prefix, StringComparison.Ordinal);

    internal static void RequireAdmission(PodWin.Core.RuntimeSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!IsAdmitted(session))
            throw new Qualification92SessionAdmissionException();
    }
}

internal sealed class Qualification92SessionAdmissionException() :
    IOException("This owner-run qualification candidate requires a podwin-qual92- session name.");
#endif
