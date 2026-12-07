namespace DeployForge.Infrastructure.Persistence;

public sealed class OutboxMessage
{
    public Guid Id { get; private set; }

    public string Type { get; private set; } = string.Empty;

    public string Payload { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset NextAttemptAt { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    public int AttemptCount { get; private set; }

    public string? LastError { get; private set; }

    private OutboxMessage() { }

    public OutboxMessage(string type, string payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        Id = Guid.NewGuid();
        Type = type;
        Payload = payload;
        CreatedAt = DateTimeOffset.UtcNow;
        NextAttemptAt = CreatedAt;
    }

    public void MarkProcessed()
    {
        ProcessedAt = DateTimeOffset.UtcNow;
        LastError = null;
    }

    public void MarkFailed(Exception exception)
    {
        AttemptCount++;
        LastError = exception.Message.Length > 2000
            ? exception.Message[..2000]
            : exception.Message;
        var delaySeconds = Math.Min(300, Math.Pow(2, AttemptCount));
        NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(delaySeconds);
    }
}
