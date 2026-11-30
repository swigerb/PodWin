using Microsoft.WSL.Containers;
using Windows.Storage.Streams;
using SdkProcess = Microsoft.WSL.Containers.Process;

namespace PodWin.Qualification.EgressProbe;

internal sealed class ProbeSession : IDisposable
{
    private readonly Session session;
    private readonly TaskCompletionSource<SessionTerminationReason> terminated =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<ProcessCrashInformation> processCrashes = [];

    public ProbeRunFile Run { get; }
    public IReadOnlyList<ProcessCrashInformation> ProcessCrashes => processCrashes;
    public Task<SessionTerminationReason> Terminated => terminated.Task;

    private ProbeSession(ProbeRunFile run, Session session)
    {
        Run = run;
        this.session = session;
        session.Terminated += OnTerminated;
        session.ProcessCrashed += OnProcessCrashed;
    }

    public static ProbeSession Create()
    {
        var run = ProbeRunFile.Create();
        var settings = new SessionSettings(run.SessionName, run.StoragePath)
        {
            CpuCount = 2,
            MemorySizeInMB = 2048,
            Timeout = TimeSpan.FromSeconds(90),
            EnableGpu = false
        };
        Session? native = null;
        try
        {
            try
            {
                native = new Session(settings);
            }
            catch (Exception ex)
            {
                throw new ProbeOperationException("session.create", ex);
            }
            try
            {
                native.Start();
            }
            catch (Exception ex)
            {
                throw new ProbeOperationException("session.start", ex);
            }
            run.MarkCreated();
            return new ProbeSession(run, native);
        }
        catch
        {
            if (native is not null)
            {
                try { native.Terminate(); } catch { }
                native.Dispose();
            }
            run.ClearIfActive();
            throw;
        }
    }

    public async Task PullImageAsync(string reference, CancellationToken token)
    {
        try
        {
            var operation = session.PullImageAsync(new PullImageOptions(reference));
            try
            {
                await operation.AsTask(token).ConfigureAwait(false);
            }
            finally
            {
                operation.Close();
            }
        }
        catch (Exception ex) when (ex is not ProbeOperationException)
        {
            throw new ProbeOperationException("image.pull", ex);
        }
    }

    public IReadOnlyDictionary<string, string> ImageDigests()
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (ImageInfo image in session.GetImages())
        {
            IBuffer sha = image.Sha256;
            byte[] bytes = new byte[sha.Length];
            DataReader reader = DataReader.FromBuffer(sha);
            try { reader.ReadBytes(bytes); }
            finally { reader.Dispose(); }
            result[image.Name] = Convert.ToHexStringLower(bytes);
        }
        return result;
    }

    public Container CreateContainer(
        string image, ContainerNetworkingMode networkingMode, IReadOnlyList<string>? init = null,
        bool standardInput = false, ProcessOutputMode outputMode = ProcessOutputMode.Discard)
    {
        var settings = new ContainerSettings(image)
        {
            NetworkingMode = networkingMode,
            InitProcess = new ProcessSettings
            {
                CommandLine = new List<string>(
                    ProbeDecisions.NormalizeInContainerCommand(
                        init ?? ["sleep", "2147483647"])),
                OutputMode = outputMode,
                EnableStandardInput = standardInput
            },
            EnableAutoRemove = false,
            EnableGpu = false,
            Privileged = false
        };
        Container? container = null;
        try
        {
            try
            {
                container = session.CreateContainer(settings);
            }
            catch (Exception ex)
            {
                throw new ProbeOperationException("container.create", ex);
            }
            try
            {
                container.Start();
                return container;
            }
            catch (Exception ex)
            {
                throw new ProbeOperationException("container.start", ex);
            }
        }
        catch
        {
            if (container is not null)
                container.Dispose();
            throw;
        }
    }

    public void Terminate() => session.Terminate();

    public async Task WaitForTerminationAsync(TimeSpan timeout)
    {
        if (terminated.Task.IsCompleted)
            return;
        await terminated.Task.WaitAsync(timeout).ConfigureAwait(false);
    }

    public void Dispose()
    {
        bool terminationIssued = terminated.Task.IsCompleted;
        try
        {
            if (!terminated.Task.IsCompleted)
            {
                session.Terminate();
                terminationIssued = true;
            }
        }
        catch
        {
        }
        try { session.Terminated -= OnTerminated; } catch { }
        try { session.ProcessCrashed -= OnProcessCrashed; } catch { }
        try { session.Dispose(); } catch { }
        if (terminationIssued)
        {
            try { Run.MarkCompleted(); } catch { }
            try { Run.ClearIfActive(); } catch { }
        }
    }

    private void OnTerminated(SessionTerminationReason reason) =>
        terminated.TrySetResult(reason);

    private void OnProcessCrashed(ProcessCrashInformation crash) => processCrashes.Add(crash);

    public static async Task<bool> CleanupActiveAsync(TimeSpan timeout)
    {
        ProbeRunRecord? record = ProbeRunFile.ReadActive();
        if (record is null)
            return false;
        if (!System.Text.RegularExpressions.Regex.IsMatch(
                record.RunId, "^[0-9a-f]{8}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant) ||
            record.SessionName != $"podwinq550-{record.RunId}" ||
            !string.Equals(Path.GetFullPath(record.StoragePath),
                Path.GetFullPath(Path.Combine(ProbeEvidenceWriter.Root, record.RunId)),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The active run file is not an EgressProbe-owned session.");
        if (!string.Equals(record.State, "created", StringComparison.Ordinal))
            return false;
        HostCommandResult inventory = await HostProbe.ReadSessionInventoryAsync(
            CancellationToken.None).ConfigureAwait(false);
        bool inventoryMeasured = inventory.ExitCode == 0 && !inventory.TimedOut;
        if (!inventoryMeasured)
            throw new InvalidOperationException(
                "The EgressProbe session inventory was unavailable; cleanup was not attempted.");
        bool sessionPresent =
            inventory.StandardOutput.Contains(record.SessionName, StringComparison.Ordinal);
        if (!sessionPresent)
        {
            if (File.Exists(ProbeRunFile.ActivePath))
                File.Delete(ProbeRunFile.ActivePath);
            if (File.Exists(ProbeRunFile.CrashPath))
            {
                ProbeCrashRecord? recordedCrash = ProbeRunFile.ReadCrash();
                if (recordedCrash is not null && recordedCrash.RunId == record.RunId)
                    File.Delete(ProbeRunFile.CrashPath);
            }
            return false;
        }

        var settings = new SessionSettings(record.SessionName, record.StoragePath)
        {
            CpuCount = 2,
            MemorySizeInMB = 2048,
            Timeout = TimeSpan.FromSeconds(90),
            EnableGpu = false
        };
        using var owned = new Session(settings);
        var terminated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SessionTerminationHandler handler = _ => terminated.TrySetResult();
        owned.Terminated += handler;
        try
        {
            owned.Start();
            owned.Terminate();
            await terminated.Task.WaitAsync(timeout).ConfigureAwait(false);
        }
        finally
        {
            owned.Terminated -= handler;
        }
        if (File.Exists(ProbeRunFile.ActivePath))
            File.Delete(ProbeRunFile.ActivePath);
        ProbeCrashRecord? crash = ProbeRunFile.ReadCrash();
        if (crash is not null && crash.RunId == record.RunId && File.Exists(ProbeRunFile.CrashPath))
            File.Delete(ProbeRunFile.CrashPath);
        return true;
    }
}

internal static class ProbeScripts
{
    public static string Read(string name)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "scripts", name);
        return ProbeDecisions.NormalizeInContainerScript(File.ReadAllText(path));
    }

    public static string Read(string name, string marker) =>
        Path.GetExtension(name) switch
        {
            ".py" => WithPythonPidFile(Read(name), marker),
            ".pl" => WithPerlPidFile(Read(name), marker),
            _ => throw new ArgumentException("The helper script must be Python or Perl.", nameof(name))
        };

    public static string WithPythonPidFile(string script, string marker)
    {
        string pidFile = ProbeProcesses.HelperPidFilePath(marker);
        return ProbeDecisions.NormalizeInContainerScript(
            "import os as _podwin_pid_os\n"
            + "with open('" + pidFile + "', 'w', encoding='ascii') as _podwin_pid_file:\n"
            + " _podwin_pid_file.write(str(_podwin_pid_os.getpid()))\n"
            + " _podwin_pid_file.write('\\n')\n"
            + script);
    }

    public static string WithPerlPidFile(string script, string marker)
    {
        string pidFile = ProbeProcesses.HelperPidFilePath(marker);
        return ProbeDecisions.NormalizeInContainerScript(
            "do { open(my $podwin_pid_file, '>', '" + pidFile
            + "') or die 'pidfile'; print {$podwin_pid_file} \"$$\\n\" or die 'pidfile';"
            + " close($podwin_pid_file) or die 'pidfile'; };\n"
            + script);
    }
}
