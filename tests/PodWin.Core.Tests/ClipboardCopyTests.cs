using System.Runtime.InteropServices;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ClipboardCopyTests
{
    [Fact]
    public void PrivateOptionsKeepCopiesOutOfHistoryAndCloudSync()
    {
        Assert.False(ClipboardWriteOptions.Private.IsAllowedInHistory);
        Assert.False(ClipboardWriteOptions.Private.IsRoamable);
    }

    [Fact]
    public void InspectCopiesArePrivate() =>
        Assert.Equal(new ClipboardWriteOptions(IsAllowedInHistory: false, IsRoamable: false), ClipboardCopy.ForInspect());

    [Fact]
    public void LogCopiesArePrivate() =>
        Assert.Equal(new ClipboardWriteOptions(IsAllowedInHistory: false, IsRoamable: false), ClipboardCopy.ForLogs());

    [Fact]
    public void CopyEvaluatesTextOnceAndPassesItWithTheRequestedOptions()
    {
        var writer = new FakeClipboardWriter();
        int calls = 0;

        bool copied = ClipboardCopy.TryCopy(writer, () => $"SECRET=value-{++calls}", ClipboardCopy.ForInspect());

        Assert.True(copied);
        Assert.Equal(1, calls);
        var write = Assert.Single(writer.Writes);
        Assert.Equal("SECRET=value-1", write.Text);
        Assert.Equal(ClipboardWriteOptions.Private, write.Options);
    }

    [Fact]
    public void TryCopyPassesNonPrivateOptionsThroughUnchanged()
    {
        var writer = new FakeClipboardWriter();
        var shared = new ClipboardWriteOptions(IsAllowedInHistory: true, IsRoamable: true);

        Assert.True(ClipboardCopy.TryCopy(writer, () => "text", shared));

        var write = Assert.Single(writer.Writes);
        Assert.Equal(shared, write.Options);
        Assert.NotEqual(ClipboardWriteOptions.Private, write.Options);
    }

    [Fact]
    public void RejectedWriteIsReportedAsUnavailable()
    {
        var writer = new FakeClipboardWriter { Result = false };

        Assert.False(ClipboardCopy.TryCopy(writer, () => "logs", ClipboardCopy.ForLogs()));
        Assert.Single(writer.Writes);
    }

    [Fact]
    public void ClipboardComFailureIsReportedAsUnavailable()
    {
#pragma warning disable CA2201 // Windows Runtime clipboard calls raise COMException, so the policy must handle that exact type.
        var writer = new FakeClipboardWriter { Failure = new COMException("busy", unchecked((int)0x800401D0)) };
#pragma warning restore CA2201

        Assert.False(ClipboardCopy.TryCopy(writer, () => "logs", ClipboardCopy.ForLogs()));
    }

    [Fact]
    public void ClipboardAccessDeniedIsReportedAsUnavailable()
    {
        var writer = new FakeClipboardWriter { Failure = new UnauthorizedAccessException() };

        Assert.False(ClipboardCopy.TryCopy(writer, () => "inspect", ClipboardCopy.ForInspect()));
    }

    [Fact]
    public void UnexpectedFailuresAreNotHidden()
    {
        var writer = new FakeClipboardWriter { Failure = new InvalidOperationException() };

        Assert.Throws<InvalidOperationException>(() =>
            ClipboardCopy.TryCopy(writer, () => "inspect", ClipboardCopy.ForInspect()));
    }

    [Fact]
    public void MissingArgumentsAreRejectedBeforeAnyWrite()
    {
        var writer = new FakeClipboardWriter();

        Assert.Throws<ArgumentNullException>(() => ClipboardCopy.TryCopy(null!, () => "x", ClipboardCopy.ForLogs()));
        Assert.Throws<ArgumentNullException>(() => ClipboardCopy.TryCopy(writer, null!, ClipboardCopy.ForLogs()));
        Assert.Empty(writer.Writes);
    }

    private sealed class FakeClipboardWriter : IClipboardTextWriter
    {
        public List<(string Text, ClipboardWriteOptions Options)> Writes { get; } = [];

        public bool Result { get; init; } = true;

        public Exception? Failure { get; init; }

        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            Writes.Add((text, options));
            if (Failure is not null)
                throw Failure;
            return Result;
        }
    }
}
