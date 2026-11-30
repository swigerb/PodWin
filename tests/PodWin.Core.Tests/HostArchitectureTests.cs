using System.Runtime.InteropServices;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class HostArchitectureTests
{
    [Theory]
    [InlineData(Architecture.X64, Architecture.X64, RuntimeArchitecture.X64)]
    [InlineData(Architecture.Arm64, Architecture.Arm64, RuntimeArchitecture.Arm64)]
    [InlineData(Architecture.Arm64, Architecture.X64, RuntimeArchitecture.Arm64)] // emulated x64 on ARM64
    [InlineData(Architecture.Arm64, Architecture.X86, RuntimeArchitecture.Arm64)]
    [InlineData(Architecture.X64, Architecture.X86, RuntimeArchitecture.Unknown)]
    [InlineData(Architecture.X86, Architecture.X86, RuntimeArchitecture.Unknown)]
    [InlineData(Architecture.Arm, Architecture.Arm, RuntimeArchitecture.Unknown)]
    public void MapsTheHostNotJustTheProcess(Architecture os, Architecture process, RuntimeArchitecture expected) =>
        Assert.Equal(expected, HostArchitecture.Map(os, process));

    [Fact]
    public void EmulatedX64OnArm64IsNeverQualified()
    {
        var context = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", "3.0.3", 26300,
            HostArchitecture.Map(Architecture.Arm64, Architecture.X64), RuntimeChannel.Direct);
        Assert.All(new[] { RuntimeOperation.Inventory, RuntimeOperation.CreateStartEnvironment },
            operation => Assert.Contains("ARM64", Assert.Single(RuntimeCapabilities.Evaluate(context, operation).UnavailableReasons)));
    }

    [Fact]
    public void CurrentMatchesTheMapperForTheRunningHost() =>
        Assert.Equal(HostArchitecture.Map(RuntimeInformation.OSArchitecture, RuntimeInformation.ProcessArchitecture),
            HostArchitecture.Current());
}
