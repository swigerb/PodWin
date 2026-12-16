using PodWin.Core;

namespace PodWin.Presentation;

// Maps stable Core validation codes to localized resource keys; the Core English
// message is for diagnostics only and never reaches the Run dialog.
public static class RunFieldErrorText
{
    public const string GenericKey = "ContainerRunErrorGeneric";

    public static string Key(RunConfigurationErrorCode code) => code switch
    {
        RunConfigurationErrorCode.NameRequired => "ContainerRunErrorNameRequired",
        RunConfigurationErrorCode.NameInvalid => "ContainerRunErrorNameInvalid",
        RunConfigurationErrorCode.CommandArgumentEmpty => "ContainerRunErrorCommandArgumentEmpty",
        RunConfigurationErrorCode.CommandArgumentInvalid => "ContainerRunErrorCommandArgumentInvalid",
        RunConfigurationErrorCode.ImageDangling => "ContainerRunErrorImageDangling",
        RunConfigurationErrorCode.ImageDigestRequired => "ContainerRunErrorImageDigestRequired",
        RunConfigurationErrorCode.ImageReferenceMismatch => "ContainerRunErrorImageReferenceMismatch",
        RunConfigurationErrorCode.ImageReferenceInvalid => "ContainerRunErrorImageReferenceInvalid",
        RunConfigurationErrorCode.SessionInvalid => "ContainerRunErrorSessionInvalid",
        RunConfigurationErrorCode.FieldNotSupported => "ContainerRunErrorFieldNotSupported",
        RunConfigurationErrorCode.PortsTooMany => "ContainerRunErrorPortsTooMany",
        RunConfigurationErrorCode.PortMappingRequired => "ContainerRunErrorPortMappingRequired",
        RunConfigurationErrorCode.PortMappingInvalid => "ContainerRunErrorPortMappingInvalid",
        RunConfigurationErrorCode.PortHostAddressNotLoopback => "ContainerRunErrorPortHostAddressNotLoopback",
        RunConfigurationErrorCode.PortHostPortOutOfRange => "ContainerRunErrorPortHostPortOutOfRange",
        RunConfigurationErrorCode.PortContainerPortOutOfRange => "ContainerRunErrorPortContainerPortOutOfRange",
        RunConfigurationErrorCode.PortRangeNotSupported => "ContainerRunErrorPortRangeNotSupported",
        RunConfigurationErrorCode.PortProtocolNotSupported => "ContainerRunErrorPortProtocolNotSupported",
        RunConfigurationErrorCode.CapabilityUnavailable => "ContainerRunErrorCapabilityUnavailable",
        RunConfigurationErrorCode.ClientVersionUnreviewed => "ContainerRunErrorClientVersionUnreviewed",
        _ => GenericKey
    };

    public static IReadOnlyList<string> Messages(
        IUiStrings strings,
        IEnumerable<RunConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(errors);

        var codes = errors.Select(error => error.Code).ToArray();
        var hasNameRequired = codes.Contains(RunConfigurationErrorCode.NameRequired);
        var hasSpecificPort = codes.Any(IsSpecificPortCode);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<string> messages = [];
        foreach (var code in codes)
        {
            if (code == RunConfigurationErrorCode.NameInvalid && hasNameRequired)
                continue;
            if (code == RunConfigurationErrorCode.PortMappingInvalid && hasSpecificPort)
                continue;
            var text = strings.GetString(Key(code));
            if (seen.Add(text))
                messages.Add(text);
        }

        return messages;
    }

    private static bool IsSpecificPortCode(RunConfigurationErrorCode code) => code is
        RunConfigurationErrorCode.PortHostAddressNotLoopback or
        RunConfigurationErrorCode.PortHostPortOutOfRange or
        RunConfigurationErrorCode.PortContainerPortOutOfRange or
        RunConfigurationErrorCode.PortRangeNotSupported or
        RunConfigurationErrorCode.PortProtocolNotSupported or
        RunConfigurationErrorCode.PortsTooMany;
}
