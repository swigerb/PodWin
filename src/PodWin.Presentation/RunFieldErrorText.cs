using System.Globalization;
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
        RunConfigurationErrorCode.PortHostPortDuplicate => "ContainerRunErrorPortHostPortDuplicate",
        RunConfigurationErrorCode.PortHostPortInUse => "ContainerRunErrorPortHostPortInUse",
        RunConfigurationErrorCode.WorkingDirectoryInvalid => "ContainerRunErrorWorkingDirectoryInvalid",
        RunConfigurationErrorCode.EnvironmentTooMany => "ContainerRunErrorEnvironmentTooMany",
        RunConfigurationErrorCode.EnvironmentNameRequired => "ContainerRunErrorEnvironmentNameRequired",
        RunConfigurationErrorCode.EnvironmentNameInvalid => "ContainerRunErrorEnvironmentNameInvalid",
        RunConfigurationErrorCode.EnvironmentNameDuplicate => "ContainerRunErrorEnvironmentNameDuplicate",
        RunConfigurationErrorCode.EnvironmentValueInvalid => "ContainerRunErrorEnvironmentValueInvalid",
        RunConfigurationErrorCode.EnvironmentValueRequired => "ContainerRunErrorEnvironmentValueRequired",
        RunConfigurationErrorCode.EnvironmentLicenseNotAccepted => "ContainerRunErrorEnvironmentLicenseNotAccepted",
        RunConfigurationErrorCode.MountsTooMany => "ContainerRunErrorMountsTooMany",
        RunConfigurationErrorCode.MountSourceRequired => "ContainerRunErrorMountSourceRequired",
        RunConfigurationErrorCode.MountFolderInvalid => "ContainerRunErrorMountFolderInvalid",
        RunConfigurationErrorCode.MountFolderNotLocal => "ContainerRunErrorMountFolderNotLocal",
        RunConfigurationErrorCode.MountFolderDriveRoot => "ContainerRunErrorMountFolderDriveRoot",
        RunConfigurationErrorCode.MountFolderProtected => "ContainerRunErrorMountFolderProtected",
        RunConfigurationErrorCode.MountFolderLink => "ContainerRunErrorMountFolderLink",
        RunConfigurationErrorCode.MountFolderMissing => "ContainerRunErrorMountFolderMissing",
        RunConfigurationErrorCode.MountFolderUnreadable => "ContainerRunErrorMountFolderUnreadable",
        RunConfigurationErrorCode.MountVolumeUnknown => "ContainerRunErrorMountVolumeUnknown",
        RunConfigurationErrorCode.MountTargetInvalid => "ContainerRunErrorMountTargetInvalid",
        RunConfigurationErrorCode.MountTargetDuplicate => "ContainerRunErrorMountTargetDuplicate",
        RunConfigurationErrorCode.RestartPolicyUnavailable => "ContainerRunErrorRestartPolicyUnavailable",
        RunConfigurationErrorCode.EnvironmentValueLineBreak => "ContainerRunErrorEnvironmentValueLineBreak",
        _ => GenericKey
    };

    /// <summary>The localized messages for these errors, grouped by the form field that they belong to.</summary>
    public static RunFormMessages ByField(IUiStrings strings, IEnumerable<RunConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(errors);

        var fields = Relevant(errors).ToLookup(error => Field(error.Code), error => Text(strings, error));
        return new(
            Joined(RunFormField.General), Joined(RunFormField.Name), Joined(RunFormField.Arguments),
            Joined(RunFormField.HostPort), Joined(RunFormField.ContainerPort), Joined(RunFormField.WorkingDirectory));

        string Joined(RunFormField field) => string.Join('\n', fields[field].Distinct(StringComparer.Ordinal));
    }

    private enum RunFormField { General, Name, Arguments, HostPort, ContainerPort, WorkingDirectory }

    private static RunFormField Field(RunConfigurationErrorCode code) => code switch
    {
        RunConfigurationErrorCode.NameRequired or RunConfigurationErrorCode.NameInvalid => RunFormField.Name,
        RunConfigurationErrorCode.CommandArgumentEmpty or RunConfigurationErrorCode.CommandArgumentInvalid =>
            RunFormField.Arguments,
        RunConfigurationErrorCode.PortContainerPortOutOfRange => RunFormField.ContainerPort,
        RunConfigurationErrorCode.PortMappingRequired or RunConfigurationErrorCode.PortMappingInvalid =>
            RunFormField.HostPort,
        RunConfigurationErrorCode.WorkingDirectoryInvalid => RunFormField.WorkingDirectory,
        _ when IsSpecificPortCode(code) => RunFormField.HostPort,
        _ => RunFormField.General
    };

    // Drops a general message when a more precise one covers the same problem.
    private static List<RunConfigurationError> Relevant(IEnumerable<RunConfigurationError> errors)
    {
        var all = errors.ToArray();
        var hasNameRequired = all.Any(error => error.Code == RunConfigurationErrorCode.NameRequired);
        var hasSpecificPort = all.Any(error => IsSpecificPortCode(error.Code));
        var firstBlank = Array.Find(all, error => error.Code == RunConfigurationErrorCode.CommandArgumentEmpty);
        return [.. all.Where(error => error.Code switch
        {
            RunConfigurationErrorCode.NameInvalid => !hasNameRequired,
            RunConfigurationErrorCode.PortMappingInvalid => !hasSpecificPort,
            RunConfigurationErrorCode.CommandArgumentInvalid => firstBlank is null,
            RunConfigurationErrorCode.CommandArgumentEmpty => ReferenceEquals(error, firstBlank),
            _ => true
        })];
    }

    private static string Text(IUiStrings strings, RunConfigurationError error)
    {
        var text = strings.GetString(Key(error.Code));
        return error.Code switch
        {
            RunConfigurationErrorCode.CommandArgumentEmpty =>
                string.Format(CultureInfo.CurrentCulture, text, error.Index.GetValueOrDefault() + 1),
            RunConfigurationErrorCode.EnvironmentValueRequired or RunConfigurationErrorCode.EnvironmentLicenseNotAccepted =>
                string.Format(CultureInfo.CurrentCulture, text, error.Subject ?? ""),
            _ => text
        };
    }

    private static bool IsSpecificPortCode(RunConfigurationErrorCode code) => code is
        RunConfigurationErrorCode.PortHostAddressNotLoopback or
        RunConfigurationErrorCode.PortHostPortOutOfRange or
        RunConfigurationErrorCode.PortContainerPortOutOfRange or
        RunConfigurationErrorCode.PortRangeNotSupported or
        RunConfigurationErrorCode.PortProtocolNotSupported or
        RunConfigurationErrorCode.PortHostPortDuplicate or
        RunConfigurationErrorCode.PortHostPortInUse or
        RunConfigurationErrorCode.PortsTooMany;
}
