using System.Collections.Immutable;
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
    public void EveryConsentFactoryUsesTheExpectedTone(string factory, ConsentTone expected)
    {
        Assert.Equal(expected, Build(factory).Tone);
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
            "RetainedRemoval" => RetainedSandboxStorageText.Consent(
                strings,
                PodWinChannelCapabilities.Direct,
                new RetainedSandboxStorageEntry(
                    Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
                    RetainedSandboxStorageState.Removable,
                    RetainedSandboxStorageIssue.None,
                    [new RetainedSandboxStorageObject(
                        "owner-v2.json", false, 1, 2, 1024,
                        new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))],
                    null)),
            _ => throw new ArgumentOutOfRangeException(nameof(factory), factory, null)
        };
    }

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
