namespace PodWin.App;

// The fake update feed of the Direct smoke build. The Store channel has no updater, so the Store smoke build
// compiles neither this file nor the update scenarios that use it.
internal sealed partial class NativeSmokeRuntime : DirectUpdates.IUpdateBackend
{
    public bool IsInstalled => ConsentPreview;

    public Task<string?> CheckAsync(CancellationToken cancellationToken)
    {
        if (!ConsentPreview)
            throw new NotSupportedException("Native smoke cannot contact an update feed.");
        cancellationToken.ThrowIfCancellationRequested();
        Record("update:check");
        return Task.FromResult<string?>("1.2.3");
    }

    public Task DownloadAsync(IProgress<int> progress, CancellationToken cancellationToken)
    {
        if (!ConsentPreview)
            throw new NotSupportedException("Native smoke cannot download updates.");
        cancellationToken.ThrowIfCancellationRequested();
        Record("update:download");
        progress.Report(100);
        return Task.CompletedTask;
    }

    public void VerifyBeforeRestart()
    {
        if (!ConsentPreview)
            throw new NotSupportedException("Native smoke cannot verify downloaded updates.");
        Record("update:verify");
    }

    public void ApplyOnExit()
    {
        if (!updateRestart && !updateRestartFailure)
            throw new NotSupportedException("Native smoke cannot apply updates.");
        if (updateRestartFailure)
        {
            Record("update:apply-refused");
            UpdateApplyOutput(UpdateApplyRefusedMarker);
            throw new IOException("Native smoke update apply was refused.");
        }
        Record("update:apply");
        UpdateApplyOutput(UpdateApplyMarker);
    }
}
