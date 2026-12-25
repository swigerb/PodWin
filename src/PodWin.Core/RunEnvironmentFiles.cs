using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace PodWin.Core;

/// <summary>A file that holds environment values for one command. Disposing it deletes the file.</summary>
public interface IRunEnvironmentFile : IDisposable
{
    string Path { get; }
}

/// <summary>
/// Where the command line route puts its environment values, so that no value is on a command line. The file is private to the
/// current user, new for every command, and deleted when the command is over, in every outcome.
/// </summary>
public interface IRunEnvironmentFileStore
{
    /// <summary>Writes the values to a new file that no other user can read. A failure never leaves a file behind.</summary>
    IRunEnvironmentFile Create(IReadOnlyList<OrdinaryRunEnvironmentValue> values);

    /// <summary>Deletes the files that an earlier run of PodWin left behind. It never throws.</summary>
    void DeleteLeftovers();
}

/// <summary>
/// The private folder for environment files. It follows the access rules of session storage: it is owned by the current user,
/// has a protected ACL with no other identity, is not a link, and holds only files that PodWin made. WSLc reads a file as the
/// same user, with the format of <c>--env-file</c>: UTF-8 without a byte order mark, one <c>NAME=value</c> on each line.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class PrivateRunEnvironmentFiles : IRunEnvironmentFileStore
{
    private const string prefix = "run-";
    private const string suffix = ".env";
    private readonly string directory;
    private readonly Func<string> newName;

    public PrivateRunEnvironmentFiles(string directory)
        : this(directory, static () => prefix + Guid.NewGuid().ToString("N") + suffix)
    {
    }

    internal PrivateRunEnvironmentFiles(string directory, Func<string> newName)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(newName);

        this.directory = directory;
        this.newName = newName;
    }

    [GeneratedRegex(@"\Arun-[0-9a-f]{32}\.env\z", RegexOptions.CultureInvariant)]
    private static partial Regex LeftoverName();

    // The TAR that a copy into a container packs, see ContainerUploadArchive. It lives in this folder, too.
    [GeneratedRegex(@"\Acopy-[0-9a-f]{32}\.tar\z", RegexOptions.CultureInvariant)]
    private static partial Regex LeftoverCopyName();

    public IRunEnvironmentFile Create(IReadOnlyList<OrdinaryRunEnvironmentValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var content = Encode(values);
        if (string.IsNullOrWhiteSpace(directory) || !System.IO.Path.IsPathFullyQualified(directory))
            throw new IOException("The folder for private environment files is not available.");

        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A current-user identity is required.");
        var root = System.IO.Path.GetFullPath(directory);
        EnsurePrivateDirectory(root, user);

        var path = System.IO.Path.Combine(root, newName());
        // CreateNew never opens an existing file, and the security descriptor is set when the file is created.
        var file = new FileInfo(path).Create(
            FileMode.CreateNew, FileSystemRights.WriteData | FileSystemRights.AppendData, FileShare.None,
            4096, FileOptions.WriteThrough, PrivateFileSecurity(user));
        try
        {
            using (file)
            {
                file.Write(content);
                file.Flush(true);
            }
        }
        catch
        {
            Delete(path);
            throw;
        }

        return new Lease(path);
    }

    public void DeleteLeftovers()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return;
            foreach (var path in Directory.EnumerateFiles(directory))
            {
                var name = System.IO.Path.GetFileName(path);
                if (LeftoverName().IsMatch(name))
                    Delete(path);
                else if (LeftoverCopyName().IsMatch(name))
                    Delete(path, overwrite: false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // The next start tries again. Nothing here may stop PodWin from starting.
        }
    }

    // One NAME=value on each line. A value that WSLc would read as more than one line, or as the end of the file, can't be
    // carried, and the policy has refused it already, so reaching one here is a defect. The message never holds a value.
    private static byte[] Encode(IReadOnlyList<OrdinaryRunEnvironmentValue> values)
    {
        var text = new StringBuilder();
        foreach (var variable in values)
        {
            var value = variable.Value.Reveal();
            if (!RunInputRules.IsEnvironmentName(variable.Name) ||
                !RunInputRules.CanBeSent(value) ||
                RunInputRules.HasEndOfFileCharacter(value) ||
                value.AsSpan().IndexOfAny('\r', '\n') >= 0)
                throw new ArgumentException("A value can't be written to an environment file.", nameof(values));
            text.Append(variable.Name).Append('=').Append(value).Append('\n');
        }

        return new UTF8Encoding(false).GetBytes(text.ToString());
    }

    /// <summary>
    /// Creates the folder when it is not there, and checks that it is private to the current user: it is owned by that user, its
    /// ACL is protected and holds that one rule, and it is not a link. Every private file of PodWin lives in such a folder.
    /// </summary>
    internal static void EnsurePrivateDirectory(string path, SecurityIdentifier user)
    {
        var parent = System.IO.Path.GetDirectoryName(path);
        if (parent is not null && !Directory.Exists(parent))
            new DirectoryInfo(parent).Create(PrivateDirectorySecurity(user));
        if (!Directory.Exists(path))
            new DirectoryInfo(path).Create(PrivateDirectorySecurity(user));

        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The folder for private files must not be a link.");
        var security = new DirectoryInfo(path).GetAccessControl();
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
        if (!security.AreAccessRulesProtected ||
            !user.Equals(security.GetOwner(typeof(SecurityIdentifier))) ||
            rules.Length != 1 ||
            !user.Equals(rules[0].IdentityReference) ||
            rules[0].AccessControlType != AccessControlType.Allow ||
            rules[0].FileSystemRights != FileSystemRights.FullControl)
            throw new IOException("The folder for private files is not private to the current user.");
    }

    private static DirectorySecurity PrivateDirectorySecurity(SecurityIdentifier user)
    {
        var security = new DirectorySecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }

    /// <summary>The security of a new private file: owned by the user, protected, and open to that user alone.</summary>
    internal static FileSecurity PrivateFileSecurity(SecurityIdentifier user)
    {
        var security = new FileSecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        return security;
    }

    // Overwriting first leaves less behind on a disk that keeps small files in its table. A file that can't be deleted now is
    // deleted at the next start. A TAR of a copy can be many gigabytes, and writing it again would take as long as the copy
    // did, so it is deleted as it is.
    private static void Delete(string path, bool overwrite = true)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!File.Exists(path))
                    return;
                if (overwrite)
                {
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
                    file.Write(new byte[(int)Math.Min(file.Length, int.MaxValue)]);
                    file.Flush(true);
                }

                File.Delete(path);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
            {
                if (attempt == 4)
                    return;
                Thread.Sleep(50);
            }
        }
    }

    private sealed class Lease(string path) : IRunEnvironmentFile
    {
        private int disposed;

        public string Path { get; } = path;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
                Delete(Path);
        }
    }
}
