using System.Text;
using DeployForge.Domain.Enums;
using Docker.DotNet;

namespace DeployForge.Infrastructure.Execution;

internal static class DockerLogReader
{
    public static async Task<string> ReadAsync(
        MultiplexedStream source,
        Func<PipelineLogStream, string, CancellationToken, Task> append,
        CancellationToken token)
    {
        // Keep only step metadata after each line has been persisted.
        var markers = new StringBuilder();
        var stdout = new LineBuffer(PipelineLogStream.StandardOutput);
        var stderr = new LineBuffer(PipelineLogStream.StandardError);
        var bytes = new byte[8192];

        while (true)
        {
            var frame = await source.ReadOutputAsync(bytes, 0, bytes.Length, token);
            if (frame.EOF)
                break;

            var line = frame.Target == MultiplexedStream.TargetStream.StandardOut ? stdout : stderr;
            for (var i = 0; i < frame.Count; i++)
            {
                if (bytes[i] == '\n')
                    await FlushAsync(line);
                else
                    line.Add(bytes[i]);
            }
        }

        await FlushAsync(stdout);
        await FlushAsync(stderr);
        return markers.ToString();

        async Task FlushAsync(LineBuffer line)
        {
            var text = line.Take();
            if (line.Stream == PipelineLogStream.StandardOutput &&
                text.StartsWith("\u001eDEPLOYFORGE_STEP_", StringComparison.Ordinal))
            {
                markers.AppendLine(text);
                return;
            }

            if (!string.IsNullOrWhiteSpace(text))
                await append(line.Stream, text, token);
        }
    }

    private sealed class LineBuffer(PipelineLogStream stream)
    {
        private const int MaxLength = 60_000;
        private readonly MemoryStream _bytes = new();

        public PipelineLogStream Stream => stream;

        public void Add(byte value)
        {
            // UTF-8 needs at most three bytes per UTF-16 code unit.
            if (_bytes.Length < MaxLength * 3)
                _bytes.WriteByte(value);
        }

        public string Take()
        {
            var value = Encoding.UTF8.GetString(_bytes.GetBuffer(), 0, (int)_bytes.Length)
                .TrimEnd('\r').Replace('\0', '\ufffd');
            _bytes.SetLength(0);
            if (value.Length <= MaxLength)
                return value;

            var end = char.IsHighSurrogate(value[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
            return value[..end];
        }
    }
}
