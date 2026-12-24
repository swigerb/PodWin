using System.Text;
using PodWin.Core;

namespace PodWin.Core.Tests;

/// <summary>
/// The stream of a WSLc process keeps nothing of its standard error but whether it named the code for turned off containers.
/// The name counts only as a whole word, the way <see cref="WslcCommandException"/> reads it, wherever the stream is cut.
/// </summary>
public sealed class ContainersBlockedScannerTests
{
    private const string name = "WSLC_E_CONTAINER_DISABLED";

    public static TheoryData<string, bool> Texts => new()
    {
        { "Error code: WSLC_E_CONTAINER_DISABLED", true },
        { "Error code: WSLC_E_CONTAINER_DISABLED\r\n", true },
        { "Error code: WSLC_E_CONTAINER_DISABLED.", true },
        { "WSLC_E_CONTAINER_DISABLED", true },
        { "WSL WSLC_E_CONTAINER_DISABLED", true },
        { "WSLC_E_CONTAINER_DISABLED WSLC_E_CONTAINER_DISABLED", true },
        { "caf\u00e9 WSLC_E_CONTAINER_DISABLED \u00e9", true },
        { "Error code: WSLC_E_CONTAINER_DISABLED_2", false },
        { "Error code: XWSLC_E_CONTAINER_DISABLED", false },
        { "Error code: 9WSLC_E_CONTAINER_DISABLED", false },
        { "Error code: _WSLC_E_CONTAINER_DISABLED", false },
        { "Error code: WSLC_E_CONTAINER_DISABLE", false },
        { "Error code: wslc_e_container_disabled", false },
        { "WSLWSLC_E_CONTAINER_DISABLED", false },
        { "WSLC_E_CONTAINER_DISABLEDWSLC_E_CONTAINER_DISABLED", false },
        { "Error code: WSLC_E_OTHER", false },
        { "", false }
    };

    [Theory]
    [MemberData(nameof(Texts))]
    public void TheNameCountsOnlyAsAWholeWord(string text, bool expected) =>
        Assert.Equal(expected, Scan(Encoding.UTF8.GetBytes(text), Encoding.UTF8.GetByteCount(text) + 1));

    [Theory]
    [MemberData(nameof(Texts))]
    public void TheAnswerIsTheSameWhereverTheStreamIsCut(string text, bool expected)
    {
        var bytes = Encoding.UTF8.GetBytes(text);

        // One byte at a time, and every cut in two.
        Assert.Equal(expected, Scan(bytes, 1));
        for (var cut = 0; cut <= bytes.Length; cut++)
        {
            var scanner = new ContainersBlockedScanner();
            scanner.Feed(bytes.AsSpan(0, cut));
            scanner.Feed(bytes.AsSpan(cut));
            scanner.Complete();
            Assert.True(expected == scanner.Found, $"Cut at {cut} of '{text}'.");
        }
    }

    [Fact]
    public void ANameThatEndedTheStreamCountsOnlyWhenTheStreamHasEnded()
    {
        var scanner = new ContainersBlockedScanner();

        scanner.Feed(Encoding.ASCII.GetBytes(name));
        Assert.False(scanner.Found);

        scanner.Complete();
        Assert.True(scanner.Found);
    }

    [Fact]
    public void WhatWasFoundStaysFoundAndTheScannerKeepsNoText()
    {
        var scanner = new ContainersBlockedScanner();
        scanner.Feed(Encoding.ASCII.GetBytes("secret-private-text " + name + "\n"));
        scanner.Feed(Encoding.ASCII.GetBytes("more-secret-text"));
        scanner.Complete();

        Assert.True(scanner.Found);
        // Its only state is a position in the name and two flags.
        var fields = typeof(ContainersBlockedScanner).GetFields(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Public);
        Assert.All(fields, field => Assert.True(
            field.FieldType == typeof(int) || field.FieldType == typeof(bool), field.Name));
    }

    private static bool Scan(byte[] bytes, int chunk)
    {
        var scanner = new ContainersBlockedScanner();
        for (var start = 0; start < bytes.Length; start += chunk)
            scanner.Feed(bytes.AsSpan(start, Math.Min(chunk, bytes.Length - start)));
        scanner.Complete();
        return scanner.Found;
    }
}
