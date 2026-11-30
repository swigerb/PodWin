namespace PodWin.App.DirectStartup;

public interface IDirectStartupFileSystem
{
    bool DirectoryExists(string path);
    bool FileExists(string path);
}

public sealed class DirectStartupCommandLocator : IDirectStartupCommandProvider
{
    private readonly Func<string?> baseDirectoryProvider;
    private readonly IDirectStartupFileSystem fileSystem;

    public DirectStartupCommandLocator()
        : this(static () => AppContext.BaseDirectory, new PhysicalDirectStartupFileSystem())
    {
    }

    public DirectStartupCommandLocator(
        Func<string?> baseDirectoryProvider,
        IDirectStartupFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(baseDirectoryProvider);
        ArgumentNullException.ThrowIfNull(fileSystem);
        this.baseDirectoryProvider = baseDirectoryProvider;
        this.fileSystem = fileSystem;
    }

    public string GetCommand()
    {
        var baseDirectory = baseDirectoryProvider();
        if (string.IsNullOrWhiteSpace(baseDirectory))
            throw new InvalidOperationException("The installed startup command could not be resolved.");

        try
        {
            var currentDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory));
            if (!string.Equals(Path.GetFileName(currentDirectory), "current", StringComparison.OrdinalIgnoreCase) ||
                !fileSystem.DirectoryExists(currentDirectory))
            {
                throw new InvalidOperationException("The installed startup command could not be resolved.");
            }

            var rootDirectory = Directory.GetParent(currentDirectory)?.FullName;
            if (rootDirectory is null || !fileSystem.DirectoryExists(rootDirectory))
                throw new InvalidOperationException("The installed startup command could not be resolved.");

            var stubPath = Path.Combine(rootDirectory, "PodWin.exe");
            var updaterPath = Path.Combine(rootDirectory, "Update.exe");
            var portableMarkerPath = Path.Combine(rootDirectory, ".portable");
            if (fileSystem.FileExists(portableMarkerPath) ||
                !fileSystem.FileExists(stubPath) ||
                !fileSystem.FileExists(updaterPath))
                throw new InvalidOperationException("The installed startup command could not be resolved.");

            return $"\"{stubPath}\"";
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            throw new InvalidOperationException("The installed startup command could not be resolved.", exception);
        }
    }

    private sealed class PhysicalDirectStartupFileSystem : IDirectStartupFileSystem
    {
        public bool DirectoryExists(string path) => Directory.Exists(path);

        public bool FileExists(string path) => File.Exists(path);
    }
}
