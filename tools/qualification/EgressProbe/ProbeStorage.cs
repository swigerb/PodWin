using System.Security.AccessControl;
using System.Security.Principal;

namespace PodWin.Qualification.EgressProbe;

internal static class ProbeStorage
{
    public static void EnsureProtectedDirectory(string path)
    {
        DirectoryInfo directory = new(path);
        SecurityIdentifier owner = WindowsIdentity.GetCurrent().User ??
            throw new InvalidOperationException("The current Windows owner could not be resolved.");
        SecurityIdentifier system = new(WellKnownSidType.LocalSystemSid, null);
        SecurityIdentifier administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
        var security = new DirectorySecurity();
        security.SetOwner(owner);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        AddFullControl(security, owner);
        AddFullControl(security, system);
        AddFullControl(security, administrators);
        if (directory.Exists)
            directory.SetAccessControl(security);
        else
            directory.Create(security);
    }

    private static void AddFullControl(DirectorySecurity security, IdentityReference identity) =>
        security.AddAccessRule(new FileSystemAccessRule(
            identity,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
}
