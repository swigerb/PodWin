using System.Text.Json.Nodes;
using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

// A fake host for the Open shell flow of the Containers page. It starts no terminal and no process.
internal sealed class ShellUiKit
{
    public static readonly RuntimeSession Session = new(70, "PodWin");
    public const string RunningId = "5555555555555555555555555555555555555555555555555555555555555555";
    public const string OtherId = "7777777777777777777777777777777777777777777777777777777777777777";

    public static RuntimeCapabilityContext Capable { get; } = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);

    public OpenShellList Shells { get; } = new();

    public FakeShellLauncher Launcher { get; } = new();

    public bool Visible { get; set; } = true;

    public RuntimeSession? PodWinSession { get; set; } = Session;

    public long Generation { get; set; } = 1;

    public Func<string, string> Inspect { get; set; } = id => InspectJson(id, "web", running: true, user: "app");

    public List<string> Reads { get; } = [];

    public List<Action> Posted { get; } = [];

    // True runs a posted action at once, like the UI thread would when it is free. False keeps it until Flush.
    public bool PostAtOnce { get; set; } = true;

    public ContainerShellHost Host => new(
        Shells, Launcher, () => Visible, () => PodWinSession, () => Generation,
        (_, id, _) =>
        {
            Reads.Add(id);
            return Task.FromResult(Inspect(id));
        },
        action =>
        {
            if (PostAtOnce)
                action();
            else
                Posted.Add(action);
        });

    public void Flush()
    {
        foreach (var action in Posted.ToArray())
            action();
        Posted.Clear();
    }

    public ContainersViewModel Model(string state = "running", string id = RunningId, string name = "web")
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([Row(state, id, name)], DateTimeOffset.UtcNow);
        model.SetMutationContext(PodWinSession, PodWinSession, Capable);
        model.ConfigureShells(Host);
        return model;
    }

    public static ContainerSummary Row(string state = "running", string id = RunningId, string name = "web") =>
        new(id, name, "example:latest", state, "Up", "");

    public static string InspectJson(string id, string name, bool running, string user)
    {
        var array = JsonNode.Parse("""
            [{"Id":"","Name":"","Created":"2026-01-01T00:00:00Z","Image":"example:latest",
              "State":{"Status":"running","Running":true,"ExitCode":0,"StartedAt":"2026-01-01T00:00:01Z","FinishedAt":""},
              "HostConfig":{"NetworkMode":"default","Memory":0,"NanoCpus":0,"Ulimits":[],
                "RestartPolicy":{"Name":"no","MaximumRetryCount":0},"CapAdd":[],"CapDrop":[]},
              "Config":{"Image":"example:latest","User":"","WorkingDir":"","Env":[],"Labels":{}},
              "Ports":{},"Mounts":[],"Labels":{},"NetworkSettings":{"Networks":{}}}]
            """)!.AsArray();
        var node = array[0]!;
        node["Id"] = id;
        node["Name"] = "/" + name;
        node["State"]!["Running"] = running;
        node["State"]!["Status"] = running ? "running" : "exited";
        node["Config"]!["User"] = user;
        return array.ToJsonString();
    }
}

internal sealed class FakeShellLauncher : IContainerShellLauncher
{
    public ShellLaunchReason Prerequisite { get; set; } = ShellLaunchReason.None;

    public List<ShellLaunchRequest> Requests { get; } = [];

    public int Checks { get; private set; }

    // What the launch does. The default opens a shell that stays open until it is canceled.
    public Func<ShellLaunchRequest, IShellLaunchGuard, IProgress<ShellLaunchState>, CancellationToken, Task<ShellLaunchResult>>
        Behavior { get; set; } = async (_, guard, progress, token) =>
    {
        progress.Report(ShellLaunchState.Pending);
        if (!await guard.IsStillValidAsync(token))
            return new(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged);
        progress.Report(ShellLaunchState.Running);
        progress.Report(ShellLaunchState.Opened);
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
        return new(ShellLaunchState.Ended);
    };

    public ShellLaunchReason CheckPrerequisites()
    {
        Checks++;
        return Prerequisite;
    }

    public Task<ShellLaunchResult> LaunchAsync(
        ShellLaunchRequest request, IShellLaunchGuard guard, IProgress<ShellLaunchState> progress,
        CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Behavior(request, guard, progress, cancellationToken);
    }
}

// A shell that has begun to start and stays pending until the test lets it go on: the test reports that it opened, and ends it.
internal sealed class PendingLaunch
{
    public IProgress<ShellLaunchState>? Progress { get; private set; }

    public TaskCompletionSource<ShellLaunchResult> End { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<ShellLaunchResult> Run(
        ShellLaunchRequest request, IShellLaunchGuard guard, IProgress<ShellLaunchState> progress, CancellationToken token)
    {
        Progress = progress;
        progress.Report(ShellLaunchState.Pending);
        return End.Task;
    }

    // The shell of the only row: the review is accepted at once, and the launch stays pending.
    public async Task<ContainerShellOpened> StartAsync(ContainersViewModel model, ShellUiKit kit)
    {
        kit.Launcher.Behavior = Run;
        return await model.OpenShellAsync(
            Assert.Single(model.Items), (_, _, _) => Task.FromResult(true), CancellationToken.None);
    }
}
