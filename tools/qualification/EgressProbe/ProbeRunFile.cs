using System.Security.Cryptography;
using System.Text.Json;

namespace PodWin.Qualification.EgressProbe;

internal sealed class ProbeRunFile
{
    public static readonly string ActivePath = Path.Combine(ProbeEvidenceWriter.Root, "active-run.json");
    public static readonly string CrashPath = Path.Combine(ProbeEvidenceWriter.Root, "crash-run.json");

    public string RunId { get; }
    public string SessionName { get; }
    public string StoragePath { get; }

    private ProbeRunFile(string runId)
    {
        RunId = runId;
        SessionName = $"podwinq550-{runId}";
        StoragePath = Path.Combine(ProbeEvidenceWriter.Root, runId);
    }

    public static ProbeRunFile Create()
    {
        ProbeRunRecord? active = ReadActive();
        if (active is not null && string.Equals(active.State, "created", StringComparison.Ordinal))
            throw new InvalidOperationException(
                "A recorded EgressProbe session is still active; run P5 recovery or --cleanup first.");
        byte[] bytes = RandomNumberGenerator.GetBytes(4);
        string runId = Convert.ToHexStringLower(bytes);
        ProbeStorage.EnsureProtectedDirectory(ProbeEvidenceWriter.Root);
        var run = new ProbeRunFile(runId);
        ProbeStorage.EnsureProtectedDirectory(run.StoragePath);
        run.Write("allocating");
        return run;
    }

    public void MarkCreated() => Write("created");
    public void MarkCompleted() => Write("completed");

    public void RecordCrash(string containerId, string helperMarker, uint? helperPid)
    {
        File.WriteAllText(CrashPath, JsonSerializer.Serialize(
            new ProbeCrashRecord(
                SessionName, RunId, StoragePath, containerId, helperMarker, helperPid),
            ProbeJson.Options));
    }

    public void ClearIfActive()
    {
        if (File.Exists(ActivePath))
        {
            try
            {
                var active = JsonSerializer.Deserialize<ProbeRunRecord>(
                    File.ReadAllText(ActivePath), ProbeJson.Options);
                if (active is not null &&
                    string.Equals(active.SessionName, SessionName, StringComparison.Ordinal))
                    File.Delete(ActivePath);
            }
            catch (IOException)
            {
            }
        }
    }

    public static ProbeRunRecord? ReadActive()
    {
        if (!File.Exists(ActivePath))
            return null;
        return JsonSerializer.Deserialize<ProbeRunRecord>(
            File.ReadAllText(ActivePath), ProbeJson.Options);
    }

    public static ProbeCrashRecord? ReadCrash()
    {
        if (!File.Exists(CrashPath))
            return null;
        return JsonSerializer.Deserialize<ProbeCrashRecord>(
            File.ReadAllText(CrashPath), ProbeJson.Options);
    }

    private void Write(string state)
    {
        string json = JsonSerializer.Serialize(
            new ProbeRunRecord(SessionName, RunId, StoragePath, state), ProbeJson.Options);
        string pending = ActivePath + ".new";
        File.WriteAllText(pending, json);
        File.Move(pending, ActivePath, overwrite: true);
    }
}
