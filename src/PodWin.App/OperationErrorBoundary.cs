using System.ComponentModel;
using System.Text.Json;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

internal static class OperationErrorBoundary
{
    public static DiscoveryNotice DiscoveryFailureNotice(DiscoveryNotice current, Exception failure, IUiStrings strings) =>
        current.IsError ? current : DiscoveryNotice.FromFailure(strings, failure);

    public static (string Title, string Message) OperationFailureNotice(
        Exception failure, IUiStrings strings, bool imagePullValidation = false)
    {
        var key = failure switch
        {
#if PODWIN_QUAL_IMAGE305
            Qualification92SessionAdmissionException => "OperationFailedQualificationSession",
#endif
            FileNotFoundException or DirectoryNotFoundException or Win32Exception { NativeErrorCode: 2 or 3 } =>
                "OperationFailedUnavailable",
            UnauthorizedAccessException or Win32Exception { NativeErrorCode: 5 } => "OperationFailedAccessDenied",
            TimeoutException => "OperationFailedTimeout",
            JsonException or FormatException or InvalidDataException => "OperationFailedResponse",
            WslcCommandException => "OperationFailedRuntime",
            ImagePullException => "OperationFailedImagePull",
            IOException => "OperationFailedIo",
            Win32Exception => "OperationFailedWindows",
            ArgumentException when imagePullValidation => "OperationFailedPullReference",
            ArgumentException => "OperationFailedValidation",
            ImagePullRefusedException => "OperationFailedPullRefused",
            _ => "OperationFailedUnknown"
        };
        return (strings.GetString("OperationFailedTitle"), strings.GetString(key));
    }

    public static async Task RunAsync(Func<Task> operation, Action<Exception> reportFailure)
    {
        try
        {
            await operation();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            reportFailure(ex);
        }
    }
}
