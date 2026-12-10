#if PODWIN_QUAL_IMAGE305
using PodWin.App.DirectStartup;

namespace PodWin.App;

internal sealed class Qualification92DirectStartupStore : IDirectStartupStore
{
    public string? ReadCommand() => null;
    public void WriteCommand(string command) { }
    public void DeleteCommand() { }
}

internal sealed class Qualification92StartupApprovalReader : IWindowsStartupApprovalReader
{
    public WindowsStartupApprovalState ReadState() => WindowsStartupApprovalState.Enabled;
}

internal sealed class Qualification92UpdateBackend : DirectUpdates.IUpdateBackend
{
    public bool IsInstalled => false;
    public Task<string?> CheckAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task DownloadAsync(IProgress<int> progress, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public void VerifyBeforeRestart() => throw new NotSupportedException();
    public void ApplyOnExit() => throw new NotSupportedException();
}
#endif
