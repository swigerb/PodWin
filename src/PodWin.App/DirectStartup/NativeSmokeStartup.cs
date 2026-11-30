namespace PodWin.App.DirectStartup;

// The smoke build must not discover or change the test user's Windows startup preferences.
public sealed class NativeSmokeStartup : IDirectStartupCommandProvider, IDirectStartupStore, IWindowsStartupApprovalReader
{
    private readonly bool consentPreview;

    public NativeSmokeStartup() : this(NativeSmokeRuntime.Instance.ConsentPreview) { }

    internal NativeSmokeStartup(bool consentPreview) => this.consentPreview = consentPreview;

    public string GetCommand() => consentPreview
        ? "\"C:\\Example\\PodWin.exe\""
        : throw new InvalidOperationException("Startup registration is unavailable in UI smoke.");
    public string? ReadCommand() => consentPreview ? null : throw new NotSupportedException();
    public void WriteCommand(string command) => throw new NotSupportedException();
    public void DeleteCommand() => throw new NotSupportedException();
    public WindowsStartupApprovalState ReadState() => throw new NotSupportedException();
}
