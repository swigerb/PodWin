namespace Windows.Networking;

// Stand-in for the WinRT host name that the SDK's port mappings take. It records the text and never resolves anything.
internal sealed class HostName(string name)
{
    public string CanonicalName { get; } = name;
}
