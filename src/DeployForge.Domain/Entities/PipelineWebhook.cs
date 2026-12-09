namespace DeployForge.Domain.Entities;

public sealed class PipelineWebhook
{
    public Guid Id { get; private set; }

    public Guid PipelineId { get; private set; }

    public string Provider { get; private set; } = string.Empty;

    public string EncryptedSecret { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    private PipelineWebhook() { }

    public PipelineWebhook(
        Guid pipelineId,
        string provider,
        string encryptedSecret)
    {
        if (pipelineId == Guid.Empty)
            throw new ArgumentException(
                "Pipeline ID is required.",
                nameof(pipelineId));

        if (!string.Equals(provider?.Trim(), "github", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(
                "Only the 'github' webhook provider is supported.",
                nameof(provider));

        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedSecret);

        Id = Guid.NewGuid();
        PipelineId = pipelineId;
        Provider = "github";
        EncryptedSecret = encryptedSecret;
        CreatedAt = DateTimeOffset.UtcNow;
        UpdatedAt = CreatedAt;
    }

    public void RotateSecret(string encryptedSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedSecret);
        EncryptedSecret = encryptedSecret;
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
