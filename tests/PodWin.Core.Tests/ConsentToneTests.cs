using System.Collections.Immutable;
using System.Reflection;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ConsentToneTests
{
    private static readonly SandboxConfig config =
        new("alpine:3.20", new NetworkPolicy([]), new SandboxLimits(300, 30), 1, 512);

    [Theory]
    [InlineData("Connect", ConsentTone.Informational)]
    [InlineData("NetworkRead", ConsentTone.Informational)]
    [InlineData("Create", ConsentTone.Informational)]
    [InlineData("Reconnect", ConsentTone.Informational)]
    [InlineData("Observe", ConsentTone.Informational)]
    [InlineData("Terminate", ConsentTone.Caution)]
    [InlineData("Exit", ConsentTone.Caution)]
    [InlineData("UnknownExit", ConsentTone.Caution)]
    [InlineData("SandboxEnable", ConsentTone.Informational)]
    [InlineData("SandboxCreate", ConsentTone.Informational)]
    [InlineData("SandboxExecute", ConsentTone.Informational)]
    [InlineData("SandboxKill", ConsentTone.Caution)]
    [InlineData("SandboxDestroy", ConsentTone.Caution)]
    [InlineData("SandboxReclaim", ConsentTone.Caution)]
    [InlineData("Download", ConsentTone.Informational)]
    [InlineData("Restart", ConsentTone.Informational)]
    [InlineData("RestartOwned", ConsentTone.Informational)]
    [InlineData("DirectStartup", ConsentTone.Informational)]
    [InlineData("StoreStartup", ConsentTone.Informational)]
    [InlineData("RetainedRemoval", ConsentTone.Caution)]
    [InlineData("Switch", ConsentTone.Informational)]
    [InlineData("CheckAndConnect", ConsentTone.Informational)]
    [InlineData("SwitchToPodWinSession", ConsentTone.Informational)]
    [InlineData("SessionNeeded", ConsentTone.Informational)]
    [InlineData("RepairStorage", ConsentTone.Informational)]
    [InlineData("RemoveEmptySessionRoot", ConsentTone.Caution)]
    [InlineData("NetworkRemove", ConsentTone.Caution)]
    [InlineData("VolumeRemove", ConsentTone.Caution)]
    [InlineData("NetworkConsentText.Create", ConsentTone.Informational)]
    [InlineData("NetworkConsentText.Attachment", ConsentTone.Informational)]
    [InlineData("VolumeConsentText.Create", ConsentTone.Informational)]
    [InlineData("ContainerStart", ConsentTone.Caution)]
    [InlineData("ContainerStop", ConsentTone.Caution)]
    [InlineData("ContainerRestart", ConsentTone.Caution)]
    [InlineData("ContainerRemove", ConsentTone.Caution)]
    [InlineData("ContainerRunConsentText.Build", ConsentTone.Caution)]
    [InlineData("ContainerRunConsentText.Review", ConsentTone.Caution)]
    [InlineData("ImageConsentText.Mutation", ConsentTone.Caution)]
    [InlineData("ImageConsentText.WithRemoveForce", ConsentTone.Caution)]
    [InlineData("ContainerCopyText.FromReview", ConsentTone.Informational)]
    [InlineData("ContainerCopyText.ToReview", ConsentTone.Caution)]
    [InlineData("OpenShellText.Review", ConsentTone.Caution)]
    [InlineData("SessionConsentText.Disconnect", ConsentTone.Informational)]
    [InlineData("SessionConsentText.DisconnectQuestion", ConsentTone.Informational)]
    [InlineData("SessionConsentText.ConnectOrSwitch", ConsentTone.Informational)]
    [InlineData("SessionConsentText.ExitWithShells", ConsentTone.Caution)]
    [InlineData("RetainedSandboxBatchText.Review", ConsentTone.Caution)]
    [InlineData("DiskCompactionText.Review", ConsentTone.Informational)]
    public void EveryConsentFactoryUsesTheExpectedTone(string factory, ConsentTone expected)
    {
        Assert.Equal(expected, Build(factory).Tone);
    }

    [Fact]
    public void EveryConsentFactoryHasAnInlineToneRow()
    {
        var method = typeof(ConsentToneTests).GetMethod(nameof(EveryConsentFactoryUsesTheExpectedTone))!;
        var listed = method.GetCustomAttributes(typeof(InlineDataAttribute), inherit: false)
            .Cast<InlineDataAttribute>()
            .Select(attribute => (string)attribute.GetData(method).First()[0]!)
            .ToHashSet(StringComparer.Ordinal);

        var discovered = DiscoverConsentFactoryNames();
        var missing = discovered.Where(name => !listed.Contains(name)).OrderBy(name => name).ToArray();
        Assert.True(missing.Length == 0,
            $"Discovered consent factories have no independent expected-tone row: {string.Join(", ", missing)}");

        var undiscovered = listed.Where(name => !discovered.Contains(name)).OrderBy(name => name).ToArray();
        Assert.True(undiscovered.Length == 0,
            $"Expected-tone rows do not correspond to discovered production consent factories: {string.Join(", ", undiscovered)}");
    }

    private static HashSet<string> DiscoverConsentFactoryNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var type in typeof(ConsentContent).Assembly.GetTypes())
        {
            foreach (var factory in type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                         .Where(method => method.ReturnType == typeof(ConsentContent) ||
                                          method.ReturnType == typeof(ContainerMutationPrompt)))
            {
                if (type == typeof(AgentMcpText) && factory.Name == nameof(AgentMcpText.Operation))
                    continue;

                var key = $"{type.Name}.{factory.Name}";
                names.Add(key switch
                {
                    "SessionConsentText.Connect" => "Connect",
                    "SessionConsentText.NetworkRead" => "NetworkRead",
                    "SessionConsentText.Create" => "Create",
                    "SessionConsentText.Reconnect" => "Reconnect",
                    "SessionConsentText.Observe" => "Observe",
                    "SessionConsentText.Terminate" => "Terminate",
                    "SessionConsentText.Exit" => "Exit",
                    "SessionConsentText.UnknownExit" => "UnknownExit",
                    "SessionConsentText.Switch" => "Switch",
                    "SessionConsentText.CheckAndConnect" => "CheckAndConnect",
                    "SessionConsentText.SwitchToPodWinSession" => "SwitchToPodWinSession",
                    "SessionConsentText.SessionNeeded" => "SessionNeeded",
                    "SessionConsentText.RepairStorage" => "RepairStorage",
                    "SessionConsentText.RemoveEmptySessionRoot" => "RemoveEmptySessionRoot",
                    "AgentMcpText.Enable" => "SandboxEnable",
                    "DistributionConsentText.DirectDownload" => "Download",
                    "DistributionConsentText.DirectRestart" => "Restart",
                    "DistributionConsentText.DirectStartup" => "DirectStartup",
                    "DistributionConsentText.StoreStartup" => "StoreStartup",
                    "RetainedSandboxStorageText.Consent" => "RetainedRemoval",
                    "NetworkConsentText.Remove" => "NetworkRemove",
                    "VolumeConsentText.Remove" => "VolumeRemove",
                    "ContainerMutationConsentText.Start" => "ContainerStart",
                    "ContainerMutationConsentText.Stop" => "ContainerStop",
                    "ContainerMutationConsentText.Restart" => "ContainerRestart",
                    "ContainerMutationConsentText.Remove" => "ContainerRemove",
                    _ => key
                });

                if (key == "DistributionConsentText.DirectRestart")
                    names.Add("RestartOwned");
            }
        }

        // Release is the person's own action, which the review of a trial names, so no agent can ask for it: there is no agent
        // consent factory for it, and AgentMcpText.Operation refuses it.
        foreach (var operation in Enum.GetNames<SandboxOperation>().Where(name => name != nameof(SandboxOperation.Release)))
            names.Add($"Sandbox{operation}");

        return names;
    }

    [Fact]
    public void ToneParticipatesInConsentContentValueEquality()
    {
        var informational = SessionConsentText.Create(
            LocalizationTests.English,
            new SessionCreationRequest("alpha-7", 2, 2048),
            RuntimeChannel.Direct);
        var caution = informational with { Tone = ConsentTone.Caution };

        Assert.NotEqual(informational, caution);
        Assert.NotEqual(informational.GetHashCode(), caution.GetHashCode());
    }

    private static RetainedSandboxStorageEntry RetainedSandbox() => new(
        Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
        RetainedSandboxStorageState.Removable,
        RetainedSandboxStorageIssue.None,
        [new RetainedSandboxStorageObject(
            "owner-v2.json", false, 1, 2, 1024,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))],
        null);

    private static ConsentContent Build(string factory)
    {
        var strings = LocalizationTests.English;
        var session = new RuntimeSession(70, "alpha-7");
        var request = new SessionCreationRequest("alpha-7", 2, 2048);
        return factory switch
        {
            "Connect" => SessionConsentText.Connect(strings, session),
            "NetworkRead" => SessionConsentText.NetworkRead(strings, session),
            "Create" => SessionConsentText.Create(strings, request, RuntimeChannel.Direct),
            "Reconnect" => SessionConsentText.Reconnect(strings, request),
            "Observe" => SessionConsentText.Observe(strings, session),
            "Terminate" => SessionConsentText.Terminate(strings, session),
            "Exit" => SessionConsentText.Exit(strings, session),
            "UnknownExit" => SessionConsentText.UnknownExit(strings, request),
            "SandboxEnable" => AgentMcpText.Enable(strings),
            "SandboxCreate" => Operation(SandboxOperation.Create),
            "SandboxExecute" => Operation(SandboxOperation.Execute),
            "SandboxKill" => Operation(SandboxOperation.Kill),
            "SandboxDestroy" => Operation(SandboxOperation.Destroy),
            "SandboxReclaim" => Operation(SandboxOperation.Reclaim),
            "Download" => DistributionConsentText.DirectDownload(strings, "1.2.3"),
            "Restart" => DistributionConsentText.DirectRestart(strings, "1.2.3", null),
            "RestartOwned" => DistributionConsentText.DirectRestart(strings, "1.2.3", session),
            "DirectStartup" => DistributionConsentText.DirectStartup(strings, @"""C:\PodWin.exe"" --startup"),
            "StoreStartup" => DistributionConsentText.StoreStartup(strings),
            "RetainedRemoval" => RetainedSandboxStorageText.Consent(strings, PodWinChannelCapabilities.Direct, RetainedSandbox()),
            "RetainedSandboxBatchText.Review" => RetainedSandboxBatchText.Review(
                strings, PodWinChannelCapabilities.Direct, [RetainedSandbox()]),
            "DiskCompactionText.Review" => DiskCompactionText.Review(
                strings, PodWinChannelCapabilities.Direct,
                new DiskCompactionDisk(
                    new DiskCompactionTarget(DiskCompactionTargetKind.Session), @"C:\alpha\storage.vhdx", 1, 2, 1024, null, "alpha-7")),
            "Switch" => SessionConsentText.Switch(strings, session, new RuntimeSession(71, "other")),
            "CheckAndConnect" => SessionConsentText.CheckAndConnect(strings, session),
            "SwitchToPodWinSession" => SessionConsentText.SwitchToPodWinSession(
                strings, RuntimeChannel.Direct,
                new SessionSwitchReview(
                    SessionSwitchPlan.Reopen, new RuntimeSession(71, "other"), "alpha-7", session, request)),
            "SessionNeeded" => SessionConsentText.SessionNeeded(
                strings, "SessionNeedLoadTitle", new SessionSwitchViewModel(strings)),
            "RepairStorage" => SessionConsentText.RepairStorage(strings, @"C:\Users\alpha\.podwin", "alpha"),
            "RemoveEmptySessionRoot" => SessionConsentText.RemoveEmptySessionRoot(
                strings, @"C:\Users\alpha\.podwin\sessions\empty"),
            "NetworkRemove" => NetworkConsentText.Remove(
                strings,
                new NetworkListItem("data", "network-id", "bridge / local", []),
                NetworkMutationPlanner.CreateRemovePlan(
                    new NetworkMutationInventory(
                        session,
                        [new NetworkMutationInventoryItem(
                            new NetworkInspect
                            {
                                Id = "network-id",
                                Name = "data",
                                Created = "",
                                Driver = "bridge",
                                Scope = "local",
                                EnableIPv4 = true,
                                EnableIPv6 = false,
                                Internal = false,
                                Attachable = false,
                                Ingress = false,
                                ConfigOnly = false,
                                ConfigFrom = new() { Network = "" },
                                IPAM = new() { Driver = "default", Options = [] },
                                Options = [],
                                Labels = [],
                                Containers = [],
                                Status = System.Text.Json.JsonSerializer.SerializeToElement(new { })
                            },
                            0)]),
                    "data",
                    new RuntimeCapabilityContext(
                        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300,
                        RuntimeArchitecture.X64, RuntimeChannel.Direct))),
            "VolumeRemove" => VolumeConsentText.Remove(
                strings,
                new VolumeSummary
                {
                    Availability = "available", Driver = "local", Group = "local", Labels = "",
                    Links = "", Mountpoint = "/var/lib/podwin/volumes/data", Name = "data",
                    Scope = "local", Size = "1 MB", Status = ""
                },
                VolumeMutationPlanner.CreateRemovePlan(
                    new VolumeInventory(
                        session,
                        [new VolumeInventoryItem(
                            new VolumeSummary
                            {
                                Availability = "available", Driver = "local", Group = "local", Labels = "",
                                Links = "", Mountpoint = "/var/lib/podwin/volumes/data", Name = "data",
                                Scope = "local", Size = "1 MB", Status = ""
                            },
                            0)],
                        DateTimeOffset.UtcNow,
                        null),
                    ["data"],
                    new RuntimeCapabilityContext(
                        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300,
                        RuntimeArchitecture.X64, RuntimeChannel.Direct))),
            "ContainerStart" => ContainerMutationConsentText.Start(strings, session, Container()).Content,
            "ContainerStop" => ContainerMutationConsentText.Stop(strings, session, Container()).Content,
            "ContainerRestart" => ContainerMutationConsentText.Restart(strings, session, Container()).Content,
            "ContainerRemove" => ContainerMutationConsentText.Remove(strings, session, Container()).Content,
            "ContainerRunConsentText.Build" => ContainerRunConsentText.Build(
                strings, ContainerRunPlan(session)),
            "ContainerRunConsentText.Review" => ContainerRunConsentText.Review(
                strings, ContainerRunPlan(session)),
            "ImageConsentText.Mutation" => ImageMutationConsent(),
            "ImageConsentText.WithRemoveForce" => ImageConsentText.WithRemoveForce(
                strings, ImageMutationConsent(), true, 1),
            "ContainerCopyText.FromReview" => ContainerCopyText.FromReview(
                strings, session, Container(), "/data/report.txt", @"C:\Dest", 1L << 30),
            "ContainerCopyText.ToReview" => ContainerCopyText.ToReview(
                strings, session, Container(),
                new PodWin.Core.ContainerCopy.ContainerUploadPlan(
                    @"C:\Source\notes.txt", "notes.txt", false,
                    [new PodWin.Core.ContainerCopy.ContainerUploadEntry("notes.txt", false, 12, 0)]),
                "/srv/app"),
            "OpenShellText.Review" => OpenShellText.Review(strings, session, "web", new string('5', 64), "app"),
            "SessionConsentText.Disconnect" => SessionConsentText.Disconnect(strings, session, new ShellCounts(1, 0)),
            "SessionConsentText.DisconnectQuestion" => SessionConsentText.DisconnectQuestion(
                strings, session, ListWithAShellIn(session))!,
            "SessionConsentText.ConnectOrSwitch" => SessionConsentText.ConnectOrSwitch(
                strings, session, new RuntimeSession(71, "other"), ListWithAShellIn(new RuntimeSession(71, "other"))),
            "SessionConsentText.ExitWithShells" => SessionConsentText.ExitWithShells(strings, new ShellCounts(1, 0)),
            "NetworkConsentText.Create" => NetworkConsentText.Create(
                strings,
                NetworkMutationPlanner.PlanCreate(
                    new NetworkMutationInventory(session, [new(NetworkInspectNamed("data", new string('a', 64)), 0)]),
                    new NetworkCreateRequest("fresh"), capable31)),
            "NetworkConsentText.Attachment" => NetworkConsentText.Attachment(
                strings,
                NetworkAttachmentPlanner.Plan(
                    new NetworkMutationInventory(
                        session, [new(NetworkInspectNamed("data", new string('a', 64)), 0)],
                        [new(new string('1', 64), "web", "running", "bridge", ["bridge"], [])]),
                    new NetworkAttachmentRequest(NetworkAttachmentAction.Connect, new string('a', 64), new string('1', 64)),
                    capable31)),
            "VolumeConsentText.Create" => VolumeConsentText.Create(
                strings,
                VolumeMutationPlanner.PlanCreate(
                    new VolumeInventory(session, [], DateTimeOffset.UtcNow, null),
                    new VolumeCreateRequest("fresh"), capable31),
                null),
            _ => throw new ArgumentOutOfRangeException(nameof(factory), factory, null)
        };
    }

    private static OpenShellList ListWithAShellIn(RuntimeSession session)
    {
        var list = new OpenShellList();
        _ = list.Begin(session, new string('5', 64), "web");
        return list;
    }

    private static readonly RuntimeCapabilityContext capable31 = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static NetworkInspect NetworkInspectNamed(string name, string id) => new()
    {
        Id = id, Name = name, Created = "", Driver = "bridge", Scope = "local", EnableIPv4 = true,
        EnableIPv6 = false, Internal = false, Attachable = false, Ingress = false, ConfigOnly = false,
        ConfigFrom = new() { Network = "" }, IPAM = new() { Driver = "default", Options = [] },
        Options = [], Labels = [], Containers = [],
        Status = System.Text.Json.JsonSerializer.SerializeToElement(new { })
    };

    private static OrdinaryContainerRunPlan ContainerRunPlan(RuntimeSession session) =>
        new(
            session,
            "synthetic/run:latest",
            "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "demo",
            [],
            null);

    private static ConsentContent ImageMutationConsent()
    {
        var inventory = new Inventory(
            [],
            [new("sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                "smoke", "latest", "1 MB")],
            DateTimeOffset.UtcNow);
        return ImageConsentText.Mutation(
            LocalizationTests.English,
            new(70, "alpha-7"),
            inventory,
            ImageMutationPlanner.CreateRemovePlan(
                inventory,
                ["sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"]));
    }

    private static ContainerSummary Container() =>
        new("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "web", "example:latest", "running", "Up", "");

    private static ConsentContent Operation(SandboxOperation operation) =>
        AgentMcpText.Operation(
            LocalizationTests.English,
            operation,
            config,
            Guid.Empty,
            operation == SandboxOperation.Create ? null : "container",
            operation == SandboxOperation.Execute ? ImmutableArray.Create("echo") : [],
            RuntimeChannel.Direct);
}
