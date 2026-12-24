using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

public sealed class FirstWriteStreamTests
{
    [Fact]
    public async Task ItSaysOnceWhenTheFirstByteIsHandedOverHoweverItIsWritten()
    {
        var bytes = "abc"u8.ToArray();
        var writes = new (string Name, Func<FirstWriteStream, Task> Write)[]
        {
            ("array", stream => { stream.Write(bytes, 0, bytes.Length); return Task.CompletedTask; }),
            ("span", stream => { stream.Write(bytes.AsSpan()); return Task.CompletedTask; }),
            ("memory", async stream => await stream.WriteAsync(bytes.AsMemory())),
#pragma warning disable CA1835 // The array overload is called on purpose: a caller can use it.
            ("array async", async stream => await stream.WriteAsync(bytes, 0, bytes.Length))
#pragma warning restore CA1835
        };

        foreach (var (name, write) in writes)
        {
            var told = 0;
            using var inner = new MemoryStream();
            using var stream = new FirstWriteStream(inner, () => told++);
            Assert.True(told == 0, $"{name}: told before any write.");

            await write(stream);
            await write(stream);

            Assert.True(told == 1, $"{name}: told {told} times.");
            Assert.Equal("abcabc", System.Text.Encoding.ASCII.GetString(inner.ToArray()));
        }
    }

    [Fact]
    public void ItNeverTellsWhenNothingIsWrittenAndDoesNotCloseTheStreamItWrapsFor()
    {
        var told = 0;
        var inner = new MemoryStream();

        using (var stream = new FirstWriteStream(inner, () => told++))
            stream.Flush();

        Assert.Equal(0, told);
        Assert.True(inner.CanWrite);
        inner.Dispose();
    }
}
