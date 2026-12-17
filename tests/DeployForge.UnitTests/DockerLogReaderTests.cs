using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Text;
using DeployForge.Infrastructure.Execution;
using Docker.DotNet;

namespace DeployForge.UnitTests;

public class DockerLogReaderTests
{
    [Fact]
    public async Task Read_ShouldBoundLongLinesAndPreserveNextLine()
    {
        var prefix = new string('a', 59_999);
        var payload = Encoding.UTF8.GetBytes(prefix + "🌍extra\nnext\n");
        var frame = new byte[8 + payload.Length];
        frame[0] = 1;
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(4), payload.Length);
        payload.CopyTo(frame, 8);
        using var source = new MultiplexedStream(new MemoryStream(frame), true);
        var lines = new List<string>();

        var markers = await DockerLogReader.ReadAsync(source, (_, line, _) =>
        {
            lines.Add(line);
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.Empty(markers);
        Assert.Equal(new[] { prefix, "next" }, lines);
    }

    [Fact]
    public async Task Read_ShouldStopWhileWaitingForMoreFramesOnCancellation()
    {
        var pipe = new Pipe();
        using var source = new MultiplexedStream(pipe.Reader.AsStream(), true);
        using var cancellation = new CancellationTokenSource();
        var reading = DockerLogReader.ReadAsync(source,
            (_, _, _) => Task.CompletedTask, cancellation.Token);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => reading.WaitAsync(TimeSpan.FromSeconds(5)));
        await pipe.Writer.CompleteAsync();
    }
}
