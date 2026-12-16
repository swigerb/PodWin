using PodWin.Core;

namespace PodWin.Presentation;

public static class RunFieldErrorText
{
    public const string GenericKey = "ContainerRunErrorGeneric";

    public static string Key(RunConfigurationErrorCode code) => GenericKey;

    public static IReadOnlyList<string> Messages(
        IUiStrings strings,
        IEnumerable<RunConfigurationError> errors) => [];
}
