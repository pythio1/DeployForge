namespace DeployForge.Domain.Entities;

public sealed class WebhookDelivery
{
    public Guid Id { get; private set; }

    public Guid PipelineWebhookId { get; private set; }

    public string DeliveryId { get; private set; } = string.Empty;

    public string EventName { get; private set; } = string.Empty;

    public DateTimeOffset ReceivedAt { get; private set; }

    private WebhookDelivery() { }

    public WebhookDelivery(
        Guid pipelineWebhookId,
        string deliveryId,
        string eventName)
    {
        if (pipelineWebhookId == Guid.Empty)
            throw new ArgumentException(
                "Pipeline webhook ID is required.",
                nameof(pipelineWebhookId));

        ArgumentException.ThrowIfNullOrWhiteSpace(deliveryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);

        Id = Guid.NewGuid();
        PipelineWebhookId = pipelineWebhookId;
        DeliveryId = deliveryId.Trim();
        EventName = eventName.Trim().ToLowerInvariant();
        ReceivedAt = DateTimeOffset.UtcNow;
    }
}
