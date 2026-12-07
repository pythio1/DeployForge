using DeployForge.Domain.Enums;

namespace DeployForge.Domain.Entities;

public sealed class PipelineRunLog
{
    public Guid Id { get; private set; }

    public Guid PipelineRunId { get; private set; }

    public long Sequence { get; private set; }

    public PipelineLogStream Stream { get; private set; }

    public string Message { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    private PipelineRunLog() { }

    public PipelineRunLog(
        Guid pipelineRunId,
        long sequence,
        PipelineLogStream stream,
        string message,
        DateTimeOffset? createdAt = null)
    {
        if (pipelineRunId == Guid.Empty)
            throw new ArgumentException("Pipeline run ID is required.", nameof(pipelineRunId));

        if (sequence < 1)
            throw new ArgumentOutOfRangeException(nameof(sequence));

        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("Log message is required.", nameof(message));

        Id = Guid.NewGuid();
        PipelineRunId = pipelineRunId;
        Sequence = sequence;
        Stream = stream;
        Message = message;
        CreatedAt = createdAt ?? DateTimeOffset.UtcNow;
    }
}
