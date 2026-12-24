using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>The folder that a copy out of a container is written into first. Only its owner and the system may open it.</summary>
[SupportedOSPlatform("windows")]
public sealed class StagingFolderTests
{
    private static string[] AccessOf(FileSystemSecurity security) => security
        .GetAccessRules(true, true, typeof(SecurityIdentifier))
        .Cast<FileSystemAccessRule>()
        .Select(rule => $"{rule.IdentityReference.Value}|{rule.FileSystemRights}|{rule.AccessControlType}")
        .Order(StringComparer.Ordinal)
        .ToArray();

    [Fact]
    public void TheStagingFolderIsOpenToTheCurrentUserAndTheSystemOnlyAndInheritsNothingFromTheChosenFolder()
    {
        using var folder = new CopyTestFolder();
        using var parent = PinnedFolder.OpenResolved(folder.Target);
        using var staging = StagingFolder.Create(parent, folder.Target);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!.Value;
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value;

        var security = new DirectoryInfo(staging.Path).GetAccessControl();

        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier))!.Value);
        Assert.Equal(
            new[] { $"{user}|FullControl|Allow", $"{system}|FullControl|Allow" }.Order(StringComparer.Ordinal),
            AccessOf(security));
        Assert.All(
            security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
            rule => Assert.False(rule.IsInherited));
    }

    [Fact]
    public void AFileCreatedInTheStagingFolderIsOpenToTheSameTwoAndNoOneElse()
    {
        using var folder = new CopyTestFolder();
        using var parent = PinnedFolder.OpenResolved(folder.Target);
        using var staging = StagingFolder.Create(parent, folder.Target);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!.Value;
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value;
        staging.Pin.CreateFile("a.txt").Dispose();

        var security = new FileInfo(Path.Combine(staging.Path, "a.txt")).GetAccessControl();

        Assert.Equal(
            new[] { $"{user}|FullControl|Allow", $"{system}|FullControl|Allow" }.Order(StringComparer.Ordinal),
            AccessOf(security));
    }
}
